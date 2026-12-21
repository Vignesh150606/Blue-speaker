"""Writes protocol-vectors.json. The C# and Kotlin tests must both reproduce it."""
import json, pathlib
from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from cryptography.hazmat.primitives.kdf.hkdf import HKDF

def hkdf(secret, salt, info, length=32):
    return HKDF(hashes.SHA256(), length, salt or None, f"blue-speaker v1 {info}".encode()).derive(secret)

secret = bytes(range(32)); laptop_id = bytes(range(0x40, 0x50)); phone_id = bytes(range(0x50, 0x60))
phone_nonce = bytes(range(0x60, 0x70)); laptop_nonce = bytes(range(0x70, 0x80))
nonce1 = bytes(range(0x80, 0x8C)); nonce2 = bytes(range(0x90, 0x9C)); session = 0x01020304
salt = phone_nonce + laptop_nonce
key_id = hkdf(secret, b"", "key id", 8)
to_phone = hkdf(secret, salt, "laptop to phone"); to_laptop = hkdf(secret, salt, "phone to laptop")

def setup(kind, nonce, key, body):
    head = b"BSPK\x01" + bytes([kind]) + key_id
    return head + nonce + AESGCM(key).encrypt(nonce, body, head)

def packet(kind, counter, key, body):
    head = bytes([kind]) + session.to_bytes(4, "big") + counter.to_bytes(8, "big")
    return head + AESGCM(key).encrypt(bytes([kind, 0, 0, 0]) + counter.to_bytes(8, "big"), body, head)

def text(s): b = s.encode(); return bytes([len(b)]) + b

def base45(data):
    alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:"
    out = ""
    for i in range(0, len(data), 2):
        part = data[i:i + 2]
        value = int.from_bytes(part, "big")
        for _ in range(len(part) + 1):
            out += alphabet[value % 45]
            value //= 45
    return out

assert base45(b"Hello!!") == "%69 VD92EX0"  # the example in RFC 9285
code = "BSPK1:" + base45(laptop_id + secret + (47801).to_bytes(2, "big") + bytes([192, 168, 1, 5, 10, 0, 0, 2]))

pcm = b"".join((((i * 37) % 65536) - 32768).to_bytes(2, "little", signed=True) for i in range(480))
v = dict(secret=secret, laptopId=laptop_id, phoneId=phone_id, phoneNonce=phone_nonce, laptopNonce=laptop_nonce,
    keyId=key_id, helloKey=hkdf(secret, b"", "hello"), welcomeKey=hkdf(secret, b"", "welcome"),
    toPhoneKey=to_phone, toLaptopKey=to_laptop,
    beacon=b"BSPK\x01\x01" + laptop_id,
    helloNonce=nonce1, hello=setup(2, nonce1, hkdf(secret, b"", "hello"), phone_nonce + phone_id + text("Asha’s phone")),
    welcomeNonce=nonce2, welcome=setup(3, nonce2, hkdf(secret, b"", "welcome"), phone_nonce + laptop_nonce + session.to_bytes(4, "big") + text("LAPTOP-1")),
    pcm=pcm, audio=packet(0x10, 7, to_phone, pcm), silence=packet(0x10, 8, to_phone, b""),
    status=packet(0x11, 3, to_phone, (9).to_bytes(8, "big") + b"\x01" + (123456789).to_bytes(8, "big")),
    ping=packet(0x20, 1, to_laptop, (123456789).to_bytes(8, "big") + (80).to_bytes(2, "big")),
    resend=packet(0x21, 2, to_laptop, (5).to_bytes(8, "big") + b"\x02" + (300).to_bytes(8, "big") + b"\x01"))
out = {k: x.hex() for k, x in v.items()} | {"session": session, "phoneName": "Asha’s phone", "laptopName": "LAPTOP-1", "pairingCode": code}
pathlib.Path(__file__).with_name("protocol-vectors.json").write_text(json.dumps(out, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")
