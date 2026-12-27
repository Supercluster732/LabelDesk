"""Build the fixed 2016 R2 label-object styles from our own TEST label.

Development tool only. There is no third-party document parser in LabelDesk.
Only the known, unencrypted, synthetic 2016 R2 source can be used here.
When a style changes, run Check bt, bt-edit, bt-second and privacy again.
"""
from pathlib import Path
import hashlib
import struct
import zipfile
import zlib

ROOT = Path(__file__).resolve().parents[1] / "LabelDesk" / "Printing"
source = (ROOT / "Enjoy16.btw").read_bytes()
if hashlib.sha256(source).hexdigest().upper() != "8332F98DDC38F7C8B5CA077E23428A30D65E149C16E71690FFEB9D4C1E75D078":
    raise ValueError("Unexpected source document")
d = zlib.decompress(source[64008:])
assert len(d) == 71756


def field(value):
    raw = value.encode("utf-16le")
    return b"\xff\xfe\xff" + bytes([len(raw)//2]) + raw


def replace(data, offset, value):
    assert data[offset:offset+3] == b"\xff\xfe\xff"
    return data[:offset] + field(value) + data[offset+4+data[offset+3]*2:]


def section(kind, data):
    return struct.pack(">I", len(data))+kind+data+struct.pack(">I",zlib.crc32(kind+data))


# Blank temporary previews. BarTender renders fresh thumbnails on SaveAs.
blank = (b"\x89PNG\r\n\x1a\n" + section(b"IHDR", struct.pack(">IIBBBBB", 3, 2, 8, 0, 0, 0, 0)) +
         section(b"IDAT", zlib.compress(b"\0\xff\xff\xff"*2)) + section(b"IEND", b""))
stamp = struct.pack("<I", len(blank)) + blank
prefix = source[:415] + stamp*2 + b"\x00\x01"
header = replace(d[:4989], 2582, "Output.prn")
tail = d[63561:]
for pos, text in [(71140, "Data.prn"), (70985, "Format.prn"), (70843, "Template.prn")]:
    tail = replace(tail, pos-63561, text)

box = bytearray(d[63827:63909])
box[41] = 1
box[66:74] = bytes(8)
records = {"prefix": prefix, "header": header, "tail": tail, "box": d[52859:53034]+box,
           "triangle": d[52859:53141], "picture": d[35183:36654],
           "placement": d[36712:36777], "handle": d[36781:36786], "endPicture": d[50487:50634]}
# Store a zero-length value. All indices refer to this normalized style.
for key, start, end, value, font in (("text",57903,59747,1365,1739),
                                     ("code128",53143,57901,1505,3247),
                                     ("ean13",18462,23178,1457,3195)):
    style = bytearray(d[start:end])
    style[font-181:font-85] = d[21476:21572]
    records[key] = replace(style,value,"")

out = ROOT / "Objects16.ld16"
with zipfile.ZipFile(out, "w") as archive:
    for key,data in records.items():
        for private in (":\\", "000000000000018", "2000000000008", "TEST000000000001"):
            assert private.encode("utf-16le") not in data
        entry = zipfile.ZipInfo(key, date_time=(2016, 1, 1, 0, 0, 0))
        entry.create_system=0
        archive.writestr(entry,data,compress_type=zipfile.ZIP_DEFLATED,compresslevel=9)
print(out, out.stat().st_size, hashlib.sha256(out.read_bytes()).hexdigest().upper())

