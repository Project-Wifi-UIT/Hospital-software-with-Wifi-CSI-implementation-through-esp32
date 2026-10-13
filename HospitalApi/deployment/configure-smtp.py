"""Run locally on Ubuntu. The app password is hidden and is never sent to Codex."""
import argparse
import getpass
import os
import smtplib
import ssl
from email.message import EmailMessage
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("--sender", required=True)
args = parser.parse_args()
if "\n" in args.sender or "\r" in args.sender or not args.sender.endswith("@gmail.com"):
    raise SystemExit("Use your Gmail sender address.")
password = getpass.getpass("Gmail APP password (not your normal password): ").replace(" ", "")
if len(password) != 16 or not password.isascii() or not password.isalnum():
    raise SystemExit("A Google app password must have 16 letters/digits, excluding spaces.")
try:
    with smtplib.SMTP("smtp.gmail.com", 587, timeout=20) as smtp:
        smtp.starttls(context=ssl.create_default_context())
        smtp.login(args.sender, password)
        message = EmailMessage()
        message["From"] = args.sender
        message["To"] = args.sender
        message["Subject"] = "Hospital server: OTP email delivery test"
        message.set_content("Your hospital server can send email. This message does not contain a login code or account password.")
        smtp.send_message(message)
except Exception as exc:
    raise SystemExit("SMTP authentication/delivery failed: " + type(exc).__name__ + ". Check your app password and Internet connection.")
folder = Path.home() / ".config/hospital-api"
folder.mkdir(mode=0o700, parents=True, exist_ok=True)
target = folder / "smtp.env"
fd = os.open(target, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
os.fchmod(fd, 0o600)
with os.fdopen(fd, "w") as stream:
    stream.write("SMTP_HOST=smtp.gmail.com\nSMTP_PORT=587\nSMTP_USERNAME=" + args.sender
                 + "\nSMTP_FROM=" + args.sender + "\nSMTP_PASSWORD=" + password
                 + "\nHOSPITAL_EMAIL_DOMAINS=hospitalX.vn,gmail.com\n")
print("SMTP verified. Private configuration saved; a test email was sent to your own inbox.")
