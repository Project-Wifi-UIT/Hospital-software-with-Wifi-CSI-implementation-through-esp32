package main

import (
	"crypto/rand"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"regexp"
	"strconv"
	"strings"

	"github.com/cloudflare/circl/abe/cpabe/tkn20"
)

const maxInput = 256 * 1024

var scopePattern = regexp.MustCompile(`^[0-9a-f]{32}$`)

type envelopeRequest struct {
	Scope         string `json:"scope"`
	Kind          string `json:"kind"`
	PolicyVersion int    `json:"policyVersion"`
	Recovery      bool   `json:"recovery"`
	Data          []byte `json:"data"`
	PrivateKey    []byte `json:"privateKey"`
}

func main() {
	if err := run(os.Args[1:]); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func run(args []string) error {
	if len(args) == 3 && args[0] == "setup" {
		return setup(args[1], args[2])
	}
	if len(args) >= 4 && args[0] == "issue-doctor" {
		return issue(args[1], args[2], "doctor", args[3:])
	}
	if len(args) == 3 && args[0] == "issue-archive" {
		return issue(args[1], args[2], "archive", nil)
	}
	if len(args) == 3 && args[0] == "issue-recovery" {
		return issue(args[1], args[2], "recovery", nil)
	}
	if len(args) == 2 && (args[0] == "wrap" || args[0] == "wrap-archive") || len(args) == 1 && args[0] == "unwrap" {
		var request envelopeRequest
		if err := json.NewDecoder(io.LimitReader(os.Stdin, maxInput)).Decode(&request); err != nil {
			return errors.New("invalid CP-ABE request")
		}
		defer clear(request.Data)
		defer clear(request.PrivateKey)
		var result []byte
		var err error
		if args[0] == "unwrap" {
			result, err = unwrap(request)
		} else {
			result, err = wrap(args[1], args[0] == "wrap-archive", request)
		}
		if err != nil {
			return err
		}
		defer clear(result)
		return json.NewEncoder(os.Stdout).Encode(result)
	}
	return errors.New("usage: hospital-abe setup <public-key> <master-key> | issue-doctor <master-key> <doctor-key> <observation|imaging>:<patient-scope>... | issue-archive <master-key> <archive-key>")
}

func setup(publicPath, masterPath string) error {
	publicKey, masterKey, err := tkn20.Setup(rand.Reader)
	if err != nil {
		return err
	}
	publicBytes, err := publicKey.MarshalBinary()
	if err != nil {
		return err
	}
	masterBytes, err := masterKey.MarshalBinary()
	if err != nil {
		return err
	}
	defer clear(masterBytes)
	if err := writeNew(publicPath, publicBytes); err != nil {
		return err
	}
	if err := writeNew(masterPath, masterBytes); err != nil {
		_ = os.Remove(publicPath)
		return err
	}
	return nil
}

func issue(masterPath, keyPath, role string, scopes []string) error {
	if len(scopes) > 50 {
		return errors.New("at most 50 patient scopes can be included in one key")
	}
	values := map[string]string{"role": role}
	for _, grant := range scopes {
		parts := strings.Split(grant, ":")
		if (len(parts) != 2 && len(parts) != 3) || (parts[0] != "observation" && parts[0] != "imaging") || !scopePattern.MatchString(parts[1]) {
			return errors.New("invalid grant: expected <observation|imaging>:<patient-scope>[:<policy-version>]")
		}
		version := 0
		if len(parts) == 3 {
			n, err := strconv.ParseInt(parts[2], 10, 32)
			if err != nil || n < 0 {
				return errors.New("invalid policy version")
			}
			version = int(n)
		}
		name := parts[0] + parts[1]
		if _, exists := values[name]; exists {
			return errors.New("duplicate access scope")
		}
		values[name] = policyValue(version)
	}
	masterBytes, err := readKey(masterPath)
	if err != nil {
		return err
	}
	defer clear(masterBytes)
	var masterKey tkn20.SystemSecretKey
	if err = masterKey.UnmarshalBinary(masterBytes); err != nil {
		return errors.New("invalid authority key")
	}
	var attrs tkn20.Attributes
	attrs.FromMap(values)
	key, err := masterKey.KeyGen(rand.Reader, attrs)
	if err != nil {
		return err
	}
	keyBytes, err := key.MarshalBinary()
	if err != nil {
		return err
	}
	defer clear(keyBytes)
	return writeNew(keyPath, keyBytes)
}

func wrap(publicPath string, archive bool, request envelopeRequest) ([]byte, error) {
	if len(request.Data) != 32 || request.PolicyVersion < 0 || (!archive || request.Scope != "") && !scopePattern.MatchString(request.Scope) {
		return nil, errors.New("invalid data key or patient scope")
	}
	encodedKey, err := readKey(publicPath)
	if err != nil {
		return nil, err
	}
	var key tkn20.PublicKey
	if err = key.UnmarshalBinary(encodedKey); err != nil {
		return nil, errors.New("invalid authority public key")
	}
	var expression string
	if request.Scope != "" {
		var category string
		switch request.Kind {
		case "Observation":
			category = "observation"
		case "ImagingStudy", "Dicom":
			category = "imaging"
		default:
			return nil, errors.New("invalid clinical resource type")
		}
		expression = "((role: doctor) and (" + category + request.Scope + ": " + policyValue(request.PolicyVersion) + "))"
	}
	if archive {
		if expression == "" {
			expression = "(role: archive)"
		} else {
			expression += " or (role: archive)"
		}
	}
	if !archive && request.Recovery {
		expression += " or (role: recovery)"
	}
	var policy tkn20.Policy
	if err = policy.FromString(expression); err != nil {
		return nil, errors.New("invalid CP-ABE policy")
	}
	return key.Encrypt(rand.Reader, policy, request.Data)
}

func policyValue(version int) string {
	if version == 0 {
		return "allowed"
	}
	return "version" + strconv.Itoa(version)
}

func unwrap(request envelopeRequest) ([]byte, error) {
	var key tkn20.AttributeKey
	if err := key.UnmarshalBinary(request.PrivateKey); err != nil {
		return nil, errors.New("invalid doctor key")
	}
	dek, err := key.Decrypt(request.Data)
	if err != nil || len(dek) != 32 {
		clear(dek)
		return nil, errors.New("cannot open the data key")
	}
	return dek, nil
}

func readKey(path string) ([]byte, error) {
	file, err := os.Open(path)
	if err != nil {
		return nil, err
	}
	defer file.Close()
	data, err := io.ReadAll(io.LimitReader(file, maxInput+1))
	if err == nil && (len(data) == 0 || len(data) > maxInput) {
		return nil, errors.New("invalid key size")
	}
	return data, err
}

func writeNew(path string, data []byte) error {
	file, err := os.OpenFile(path, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if err != nil {
		return err
	}
	_, writeErr := file.Write(data)
	if err = errors.Join(writeErr, file.Close()); err != nil {
		_ = os.Remove(path)
	}
	return err
}
