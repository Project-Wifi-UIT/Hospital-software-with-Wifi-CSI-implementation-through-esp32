"""Loopback contract test with in-memory synthetic identities and responses."""
import contextlib
from http.server import BaseHTTPRequestHandler, HTTPServer
import io
import json
import threading
from types import SimpleNamespace
import unittest
from uuid import UUID, uuid4

import phase2_staging_acceptance as runner


class Phase2AcceptanceTest(unittest.TestCase):
    def exercise(self, abort_at_preview=False, deny_authorized_image=False, allow_legacy_write=False):
        settings = SimpleNamespace(
            clinical_patient_id="SYN-FHIR-1", viewer_patient_id="SYN-HOSPITAL-1",
            patient_scope=uuid4(), record_id=uuid4(), instance_uid="2.25.12345",
            sponsor_appointment=uuid4(), approver_appointment=uuid4(),
            officer_appointment=uuid4(), recipient_appointment=uuid4(),
            wrong_scope_appointment=uuid4(), duration_minutes=20,
            doctor_staff_id="BV-DM901", other_doctor_staff_id="BV-DM902",
        )
        keys = dict.fromkeys(["sponsor", "approver", "officer", "admin", "doctor", "other_doctor"])
        tokens = {actor: uuid4().hex for actor in keys}
        identities = {token: actor for actor, token in tokens.items()}
        people = dict(zip(keys, ["BV-DM903", "BV-DM904", "BV-DM905", "BV-DM906", "BV-DM901", "BV-DM902"]))
        studies = "/api/imaging/patients/SYN-HOSPITAL-1/studies"
        image = f"{studies}/{settings.record_id}/images/2.25.12345"
        grant = "/api/admin/clinical/patients/SYN-FHIR-1/grants/BV-DM901"
        requests = []
        terms = []
        revision = 0

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def reply(self, status, body=None):
                payload = json.dumps(body).encode() if body is not None else b""
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(payload)))
                self.end_headers()
                self.wfile.write(payload)

            def request(self):
                nonlocal revision
                actor = identities[self.headers["Authorization"].removeprefix("Bearer ")]
                body = json.loads(self.rfile.read(int(self.headers["Content-Length"]))) if self.headers.get("Content-Length") else None
                requests.append((actor, self.command, self.path, body))
                allowed = actor == "doctor" and revision in (3, 5)
                if self.path == "/api/me":
                    return self.reply(200, {"success": True, "user": {
                        "userId": list(keys).index(actor) + 11, "staffId": people[actor], "approvalStatus": "APPROVED",
                        "isAdmin": actor == "admin", "approvedRole": "Nurse" if actor == "officer" else "Doctor",
                        "email": "synthetic@example.invalid", "ignored": tokens[actor]}})
                if self.path == "/api/imaging/patients":
                    return self.reply(200, {"patients": [{"patientId": "SYN-HOSPITAL-1"}] if allowed else [], "truncated": False})
                if self.path == studies:
                    return self.reply(200, {"studies": [{"recordId": str(settings.record_id), "imageId": "2.25.12345"}], "truncated": False}) if allowed else self.reply(404)
                if self.path == image:
                    if not allowed or deny_authorized_image:
                        return self.reply(404)
                    return self.reply(200, {"kind": "Dicom", "id": str(uuid4()), "scope": str(settings.patient_scope),
                                            "ciphertext": "c3ludGhldGlj", "nonce": "YQ==", "tag": "YQ==", "wrappedKey": "YQ=="})
                if self.path == grant and actor == "admin":
                    if self.command == "PUT":
                        if allow_legacy_write:
                            revision = 5
                            return self.reply(200)
                        return self.reply(403)
                    return self.reply(200, {"scope": str(settings.patient_scope), "grant": {
                        "readImaging": revision == 3, "expiresAt": terms[0]["endsAt"] if revision == 3 else None}, "revision": revision})
                if self.path == grant + "/revoke" and actor == "admin":
                    revision = 4
                    return self.reply(200, {"scope": str(settings.patient_scope), "grant": {"readImaging": False}, "revision": revision})
                prefix = "/api/clinical/patients/SYN-FHIR-1/imaging-assignments/"
                if self.command == "POST" and self.path.startswith(prefix):
                    assignment, step = self.path[len(prefix):].split("/")
                    UUID(assignment)
                    if body["expectedRevision"] != revision or terms and body["terms"] != terms[0]:
                        return self.reply(409)
                    if step == "sponsor" and actor == "sponsor" and revision == 0:
                        terms.append(body["terms"])
                    elif step == "approve" and actor == "approver" and revision == 1 and body["actorAppointment"] == str(settings.approver_appointment):
                        pass
                    elif step == "activate" and actor == "officer" and revision == 2:
                        pass
                    else:
                        return self.reply(403)
                    revision += 1
                    return self.reply(200, {"assignmentId": assignment, "revision": revision})
                return self.reply(500)

            do_GET = do_POST = do_PUT = request

        server = HTTPServer(("127.0.0.1", 0), Handler)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        prompts = []

        def confirm(step):
            prompts.append((step, revision))
            if step == "preview" and abort_at_preview:
                raise KeyboardInterrupt

        output = io.StringIO()
        thread.start()
        try:
            api = runner.StageApi(f"http://127.0.0.1:{server.server_port}", tokens)
            with contextlib.redirect_stdout(output):
                if abort_at_preview:
                    with self.assertRaises(KeyboardInterrupt):
                        runner.run(settings, api, confirm)
                elif deny_authorized_image:
                    with self.assertRaisesRegex(runner.AcceptanceError, "authorized.image"):
                        runner.run(settings, api, confirm)
                elif allow_legacy_write:
                    with self.assertRaisesRegex(runner.AcceptanceError, "before.legacy-admin-put"):
                        runner.run(settings, api, confirm)
                else:
                    runner.run(settings, api, confirm)
        finally:
            server.shutdown()
            thread.join()
            server.server_close()

        self.assertEqual(4, revision, "A sponsored demo is revoked even if a later check fails")
        revokes = [i for i, (_, _, path, _) in enumerate(requests) if path == grant + "/revoke"]
        self.assertEqual(1, len(revokes))
        i = revokes[0]
        self.assertEqual(("admin", "POST", grant + "/revoke", {"permission": "ReadImaging", "rotate": False}), requests[i])
        self.assertIn(("doctor", "GET", "/api/me", None), requests[i + 1:])
        self.assertIn(("doctor", "GET", image, None), requests[i + 1:])
        self.assertIn(("other_doctor", "GET", image, None), requests[:i])
        if allow_legacy_write:
            self.assertEqual([("preflight", 0)], prompts)
            self.assertFalse(terms)
            return
        self.assertEqual([("preflight", 0)] + ([] if deny_authorized_image else [("preview", 3)])
                         + ([] if abort_at_preview or deny_authorized_image else [("cleared", 4)]), prompts)
        steps = [(actor, path.rsplit("/", 1)[1], body["expectedRevision"], body["actorAppointment"])
                 for actor, _, path, body in requests[:i] if "/imaging-assignments/" in path]
        self.assertIn(("sponsor", "approve", 1, str(settings.sponsor_appointment)), steps)
        self.assertIn(("doctor", "approve", 1, str(settings.recipient_appointment)), steps)
        self.assertIn(("approver", "approve", 1, str(settings.wrong_scope_appointment)), steps)
        self.assertIn(("approver", "approve", 0, str(settings.approver_appointment)), steps)
        self.assertIn(("officer", "activate", 1, str(settings.officer_appointment)), steps)
        self.assertEqual(15, terms[0]["accountId"])
        self.assertEqual("BV-DM901", terms[0]["staffId"])
        self.assertEqual("ReadImaging", terms[0]["permission"])
        self.assertEqual(str(settings.patient_scope), terms[0]["patientScope"])
        for value in [*tokens.values(), "synthetic@example.invalid", "c3ludGhldGlj"]:
            self.assertNotIn(value, output.getvalue())

    def test_full_sequence_and_same_session_after_revocation(self):
        self.exercise()

    def test_operator_abort_revokes_active_assignment(self):
        self.exercise(abort_at_preview=True)

    def test_unexpected_image_denial_fails_and_revokes_active_assignment(self):
        self.exercise(deny_authorized_image=True)

    def test_unexpected_legacy_put_success_fails_and_revokes_legacy_grant(self):
        self.exercise(allow_legacy_write=True)


if __name__ == "__main__":
    unittest.main()
