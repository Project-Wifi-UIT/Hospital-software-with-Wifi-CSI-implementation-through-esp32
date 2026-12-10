FROM --platform=$BUILDPLATFORM golang:1.27.4 AS abe
ARG TARGETOS
ARG TARGETARCH
WORKDIR /src
COPY HospitalAbe/go.mod HospitalAbe/go.sum ./
RUN go mod download
COPY HospitalAbe/main.go ./
RUN CGO_ENABLED=0 GOOS=$TARGETOS GOARCH=$TARGETARCH go build -trimpath -o /hospital-abe .

FROM orthancteam/orthanc:26.9.0
RUN apt-get update && apt-get install -y --no-install-recommends python3-cryptography python3-pydicom && rm -rf /var/lib/apt/lists/*
COPY --from=abe /hospital-abe /usr/local/bin/hospital-abe
COPY HospitalApi/deployment/orthanc-encrypted-storage.py /opt/hospital/orthanc-encrypted-storage.py
COPY HospitalApi/deployment/orthanc-clinical-gateway.lua /opt/hospital/orthanc-clinical-gateway.lua
ENV HOSPITAL_ABE_TOOL=/usr/local/bin/hospital-abe
