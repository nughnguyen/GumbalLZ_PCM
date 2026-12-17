#!/usr/bin/env python3
"""Sinh icon GumballZ (.ico) bằng Python thuần, không cần thư viện ngoài.

Repo chỉ chứa text nên icon không commit sẵn; scripts/fetch-binaries.ps1
gọi file này lúc build để tạo src/GumballZiPhoneFF/Assets/GumballZ.ico.
Icon vẽ đơn giản: nền bo góc xanh đậm, chữ G cam ở giữa.
"""
import struct
import sys
import zlib
from pathlib import Path

SIZES = (16, 24, 32, 48, 64, 128, 256)
BG = (20, 26, 46, 255)        # xanh đậm
FG = (255, 138, 0, 255)       # cam GumballZ
CLEAR = (0, 0, 0, 0)

# Chữ G dạng pixel 5x7.
GLYPH_G = (
    "01110",
    "10001",
    "10000",
    "10111",
    "10001",
    "10001",
    "01110",
)


def render(size):
    """Trả về list các hàng pixel RGBA cho icon kích thước size."""
    radius = max(2, size // 5)
    # Vùng chữ G: chiếm khoảng 56% chiều ngang, căn giữa.
    glyph_w = max(5, int(size * 0.56))
    glyph_h = max(7, int(glyph_w * 7 / 5))
    if glyph_h > size - 4:
        glyph_h = size - 4
        glyph_w = int(glyph_h * 5 / 7)
    x0 = (size - glyph_w) // 2
    y0 = (size - glyph_h) // 2
    rows = []
    for y in range(size):
        row = []
        for x in range(size):
            # Bo góc: ngoài vùng bo góc thì trong suốt.
            cx = min(x, size - 1 - x)
            cy = min(y, size - 1 - y)
            if cx < radius and cy < radius:
                dx = radius - cx
                dy = radius - cy
                if dx * dx + dy * dy > radius * radius:
                    row.append(CLEAR)
                    continue
            pixel = BG
            if x0 <= x < x0 + glyph_w and y0 <= y < y0 + glyph_h:
                gx = (x - x0) * 5 // glyph_w
                gy = (y - y0) * 7 // glyph_h
                if GLYPH_G[gy][gx] == "1":
                    pixel = FG
            row.append(pixel)
        rows.append(row)
    return rows


def png_bytes(size):
    rows = render(size)
    raw = b"".join(
        b"\x00" + b"".join(struct.pack("4B", *px) for px in row) for row in rows
    )

    def chunk(tag, data):
        return (
            struct.pack(">I", len(data))
            + tag
            + data
            + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
        )

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)  # RGBA 8-bit
    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", ihdr)
        + chunk(b"IDAT", zlib.compress(raw, 9))
        + chunk(b"IEND", b"")
    )


def ico_bytes():
    images = [(size, png_bytes(size)) for size in SIZES]
    header = struct.pack("<HHH", 0, 1, len(images))
    offset = len(header) + 16 * len(images)
    entries = b""
    body = b""
    for size, data in images:
        entries += struct.pack(
            "<BBBBHHII",
            0 if size >= 256 else size,
            0 if size >= 256 else size,
            0,
            0,
            1,
            32,
            len(data),
            offset,
        )
        body += data
        offset += len(data)
    return header + entries + body


def main():
    if len(sys.argv) > 1:
        out = Path(sys.argv[1])
    else:
        out = (
            Path(__file__).resolve().parent.parent
            / "src/GumballZiPhoneFF/Assets/GumballZ.ico"
        )
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_bytes(ico_bytes())
    print(f"Da sinh icon: {out}")


if __name__ == "__main__":
    main()
