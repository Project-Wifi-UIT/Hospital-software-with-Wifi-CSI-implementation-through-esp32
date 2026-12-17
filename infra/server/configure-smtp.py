# Cau hinh gui email cho phien ban cu va gui thu mot email.
# Khong can cho TOTP hien tai; chay script nay se lien lac dich vu email.
"""Run locally on Ubuntu. The app password is hidden and is never sent to Codex."""
import argparse
import getpass
import os
import smtplib
import ssl
from email.message import EmailMessage
from pathlib import Path

# Kiem tra dia chi Gmail gui thu va doc mat khau ung dung 16 ky tu nhap an tu ban phim.
parser = argparse.ArgumentParser()
parser.add_argument("--sender", required=True)
args = parser.parse_args()
if "\n" in args.sender or "\r" in args.sender or not args.sender.endswith("@gmail.com"):
    raise SystemExit("Use your Gmail sender address.")
password = getpass.getpass("Gmail APP password (not your normal password): ").replace(" ", "")
if len(password) != 16 or not password.isascii() or not password.isalnum():
    raise SystemExit("A Google app password must have 16 letters/digits, excluding spaces.")
# Thu dang nhap SMTP Gmail qua STARTTLS va gui mot thu kiem tra den chinh tai khoan gui.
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
# Luu cau hinh SMTP vao smtp.env voi quyen 600 de chi chu so huu doc duoc.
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
