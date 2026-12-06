"""Pure Python RFC 8032 Ed25519 implementation and manifest signing CLI."""

from __future__ import annotations

import argparse
import base64
import binascii
import hashlib
import json
from pathlib import Path
import secrets
import sys

q = 2**255 - 19
l = 2**252 + 27742317777372353535851937790883648493


def _inv(z: int) -> int:
    return pow(z, q - 2, q)


d = (-121665 * _inv(121666)) % q
I = pow(2, (q - 1) // 4, q)


def H(m: bytes) -> bytes:
    """Compute SHA-512 digest."""
    return hashlib.sha512(m).digest()


def Hint(m: bytes) -> int:
    """Compute little-endian integer from SHA-512 digest."""
    return int.from_bytes(H(m), "little")


def _xrecover(y: int) -> int:
    xx = ((y * y - 1) * _inv(d * y * y + 1)) % q
    x = pow(xx, (q + 3) // 8, q)
    if (x * x - xx) % q != 0:
        x = (x * I) % q
    if x % 2 != 0:
        x = q - x
    return x


_By = (4 * _inv(5)) % q
_Bx = _xrecover(_By)
B = (_Bx % q, _By % q, 1, (_Bx * _By) % q)
_IDENTITY = (0, 1, 1, 0)


def edwards_add(
    P: tuple[int, int, int, int], Q: tuple[int, int, int, int]
) -> tuple[int, int, int, int]:
    """Add two points in extended twisted Edwards coordinates."""
    X1, Y1, Z1, T1 = P
    X2, Y2, Z2, T2 = Q
    A = ((Y1 - X1) * (Y2 - X2)) % q
    B_ = ((Y1 + X1) * (Y2 + X2)) % q
    C = (2 * d * T1 * T2) % q
    D = (2 * Z1 * Z2) % q
    E = (B_ - A) % q
    F = (D - C) % q
    G = (D + C) % q
    H_ = (B_ + A) % q
    X3 = (E * F) % q
    Y3 = (G * H_) % q
    T3 = (E * H_) % q
    Z3 = (F * G) % q
    return (X3, Y3, Z3, T3)


def scalarmult(P: tuple[int, int, int, int], e: int) -> tuple[int, int, int, int]:
    """Multiply an Edwards curve point by a non-negative integer scalar."""
    Q = _IDENTITY
    N = P
    while e > 0:
        if e & 1:
            Q = edwards_add(Q, N)
        N = edwards_add(N, N)
        e >>= 1
    return Q


def _encodepoint(P: tuple[int, int, int, int]) -> bytes:
    X, Y, Z, _ = P
    zinv = _inv(Z)
    x = (X * zinv) % q
    y = (Y * zinv) % q
    enc = bytearray(y.to_bytes(32, "little"))
    if x & 1:
        enc[31] |= 0x80
    return bytes(enc)


def _decodepoint(s: bytes) -> tuple[int, int, int, int]:
    if len(s) != 32:
        raise ValueError("Point encoding must be 32 bytes")
    unclamped = int.from_bytes(s, "little")
    sign = (unclamped >> 255) & 1
    y = unclamped & ((1 << 255) - 1)
    if y >= q:
        raise ValueError("y coordinate out of range")
    u = (y * y - 1) % q
    v = (d * y * y + 1) % q
    v3 = (v * v * v) % q
    v7 = (v3 * v3 * v) % q
    x = (u * v3 * pow((u * v7) % q, (q - 5) // 8, q)) % q
    check = (v * x * x) % q
    if check == u:
        pass
    elif check == (-u) % q:
        x = (x * I) % q
    else:
        raise ValueError("Point is not on curve")
    if x == 0 and sign == 1:
        raise ValueError("Invalid negative zero x coordinate")
    if (x & 1) != sign:
        x = q - x
    return (x, y, 1, (x * y) % q)


def _clamp_scalar(h_first32: bytes) -> int:
    a_bytes = bytearray(h_first32)
    a_bytes[0] &= 248
    a_bytes[31] &= 127
    a_bytes[31] |= 64
    return int.from_bytes(a_bytes, "little")


def publickey(seed32: bytes) -> bytes:
    """Derive 32-byte Ed25519 public key from a 32-byte seed."""
    if not isinstance(seed32, (bytes, bytearray)) or len(seed32) != 32:
        raise ValueError("seed32 must be 32 bytes")
    h = H(bytes(seed32))
    a = _clamp_scalar(h[:32])
    return _encodepoint(scalarmult(B, a))


def signature(seed32: bytes, msg: bytes) -> bytes:
    """Sign msg with a 32-byte Ed25519 seed per RFC 8032."""
    if not isinstance(seed32, (bytes, bytearray)) or len(seed32) != 32:
        raise ValueError("seed32 must be 32 bytes")
    h = H(bytes(seed32))
    a = _clamp_scalar(h[:32])
    prefix = h[32:64]
    pub = _encodepoint(scalarmult(B, a))
    r = Hint(prefix + msg) % l
    R_bytes = _encodepoint(scalarmult(B, r))
    k = Hint(R_bytes + pub + msg) % l
    S = (r + k * a) % l
    return R_bytes + S.to_bytes(32, "little")


def checkvalid(pub: bytes, msg: bytes, sig: bytes) -> bool:
    """Verify a 64-byte Ed25519 signature against a 32-byte public key and message."""
    if not isinstance(pub, (bytes, bytearray)) or len(pub) != 32:
        return False
    if not isinstance(sig, (bytes, bytearray)) or len(sig) != 64:
        return False
    try:
        A = _decodepoint(bytes(pub))
        R = _decodepoint(bytes(sig[:32]))
    except ValueError:
        return False
    S = int.from_bytes(sig[32:64], "little")
    if S >= l:
        return False
    k = Hint(bytes(sig[:32]) + bytes(pub) + bytes(msg)) % l
    lhs = scalarmult(B, S)
    rhs = edwards_add(R, scalarmult(A, k))
    return (
        (lhs[0] * rhs[2] - rhs[0] * lhs[2]) % q == 0
        and (lhs[1] * rhs[2] - rhs[1] * lhs[2]) % q == 0
    )


def _decode_b64_strict(value: str) -> bytes:
    return base64.b64decode(value.strip().encode("ascii"), validate=True)


def _cmd_generate(args: argparse.Namespace) -> int:
    out_private = Path(args.out_private)
    out_public_json = Path(args.out_public_json)
    key_id = args.key_id

    if out_private.exists():
        print(f"Refusing to overwrite existing private key: {out_private}", file=sys.stderr)
        return 1

    seed = secrets.token_bytes(32)
    pub = publickey(seed)

    out_private.parent.mkdir(parents=True, exist_ok=True)
    out_private.write_text(base64.b64encode(seed).decode("ascii") + "\n", encoding="utf-8")

    if out_public_json.exists():
        data = json.loads(out_public_json.read_text(encoding="utf-8"))
        if not isinstance(data, dict) or not isinstance(data.get("keys", {}), dict):
            print(f"Malformed public keys JSON: {out_public_json}", file=sys.stderr)
            return 1
        if "keys" not in data:
            data["keys"] = {}
    else:
        data = {"keys": {}}

    data["keys"][key_id] = base64.b64encode(pub).decode("ascii")
    out_public_json.parent.mkdir(parents=True, exist_ok=True)
    out_public_json.write_text(json.dumps(data, indent=2, sort_keys=True) + "\n", encoding="utf-8")

    print(f"Public key written for key-id '{key_id}'.")
    print(f"Public keys JSON: {out_public_json}")
    print(f"Private key file: {out_private}")
    print("Store the private key file contents as GitHub secret UPDATE_SIGNING_PRIVATE_KEY_B64 and never commit it.")
    return 0


def _cmd_sign(args: argparse.Namespace) -> int:
    try:
        seed = _decode_b64_strict(args.private_key_base64)
    except (binascii.Error, UnicodeEncodeError):
        print("Invalid base64 private key.", file=sys.stderr)
        return 1
    if len(seed) != 32:
        print("Private key must decode to 32 bytes.", file=sys.stderr)
        return 1

    payload = Path(args.payload_file).read_bytes()
    sig = signature(seed, payload)
    envelope = {
        "keyId": args.key_id,
        "signatureBase64": base64.b64encode(sig).decode("ascii"),
        "payloadBase64": base64.b64encode(payload).decode("ascii"),
    }
    out_path = Path(args.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(envelope, indent=2) + "\n", encoding="utf-8")
    print(f"Signed envelope written to {out_path} (key-id '{args.key_id}').")
    return 0


def _cmd_verify(args: argparse.Namespace) -> int:
    try:
        keys_doc = json.loads(Path(args.public_keys_json).read_text(encoding="utf-8"))
        envelope = json.loads(Path(args.envelope).read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError, UnicodeDecodeError):
        print("Malformed or unreadable JSON input.")
        return 3

    if not isinstance(keys_doc, dict) or not isinstance(keys_doc.get("keys"), dict):
        print("Malformed public keys JSON.")
        return 3
    if not isinstance(envelope, dict):
        print("Malformed envelope JSON.")
        return 3

    key_id = envelope.get("keyId")
    sig_b64 = envelope.get("signatureBase64")
    payload_b64 = envelope.get("payloadBase64")
    if not isinstance(key_id, str) or not isinstance(sig_b64, str) or not isinstance(payload_b64, str):
        print("Malformed envelope fields.")
        return 3

    pub_b64 = keys_doc["keys"].get(key_id)
    if not isinstance(pub_b64, str):
        print(f"Unknown key-id: {key_id}")
        return 3

    try:
        pub = _decode_b64_strict(pub_b64)
        sig = _decode_b64_strict(sig_b64)
        payload = _decode_b64_strict(payload_b64)
    except (binascii.Error, UnicodeEncodeError):
        print("Malformed base64 data.")
        return 3

    if len(pub) != 32 or len(sig) != 64:
        print("Malformed key or signature length.")
        return 3

    if checkvalid(pub, payload, sig):
        print(f"Signature valid (key-id '{key_id}').")
        return 0

    print(f"Invalid signature (key-id '{key_id}').")
    return 2


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Ed25519 keygen, signing, and verification CLI.")
    subparsers = parser.add_subparsers(dest="command", required=True)

    gen_parser = subparsers.add_parser("generate", help="Generate a new Ed25519 keypair.")
    gen_parser.add_argument("--out-private", required=True, help="Output path for base64 private seed.")
    gen_parser.add_argument("--out-public-json", required=True, help="Public keys JSON file to update.")
    gen_parser.add_argument("--key-id", default="stable", help="Key identifier (default: stable).")
    gen_parser.set_defaults(func=_cmd_generate)

    sign_parser = subparsers.add_parser("sign", help="Sign a payload file into a JSON envelope.")
    sign_parser.add_argument("--private-key-base64", required=True, help="Base64-encoded 32-byte private seed.")
    sign_parser.add_argument("--payload-file", required=True, help="Path to payload file.")
    sign_parser.add_argument("--key-id", default="stable", help="Key identifier (default: stable).")
    sign_parser.add_argument("--out", required=True, help="Output path for signed JSON envelope.")
    sign_parser.set_defaults(func=_cmd_sign)

    verify_parser = subparsers.add_parser("verify", help="Verify a signed JSON envelope.")
    verify_parser.add_argument("--public-keys-json", required=True, help="Path to public keys JSON file.")
    verify_parser.add_argument("--envelope", required=True, help="Path to signed JSON envelope.")
    verify_parser.set_defaults(func=_cmd_verify)

    args = parser.parse_args(argv)
    return int(args.func(args))


if __name__ == "__main__":
    raise SystemExit(main())
