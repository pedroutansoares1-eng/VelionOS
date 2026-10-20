"""Gera wwwroot/favicon.ico com o "V" da marca em 32x32 e 16x16.

Sem PIL no ambiente: o ICO é montado byte a byte (ICONDIR + um BITMAPINFOHEADER
por imagem + pixels BGRA + máscara AND), que é exatamente o formato lido pelos
navegadores. O 16x16 importa para abas pequenas e atalhos de desktop.

Reproduzir: python3 scripts/gerar_favicon.py
"""

import struct
import pathlib

# Mesmas cores do gradiente de .brand-icon (landing.css e site.css).
TEAL = (0x2A, 0x9D, 0x8F)
NAVY = (0x12, 0x3C, 0x69)

# "V" em grade 7x7, escalado para caber na imagem.
GLIFO = [
    "1000001",
    "1000001",
    "1000001",
    "0100010",
    "0100010",
    "0010100",
    "0001000",
]


class Desenho:
    def __init__(self, tamanho):
        self.tamanho = tamanho
        self.raio = max(3, round(tamanho * 7 / 32))
        self.escala = max(2, tamanho // 8)
        self.margem = (tamanho - len(GLIFO) * self.escala) // 2

    def dentro(self, x, y):
        """Cantos arredondados: distância ao centro do arco de cada canto."""
        limite = self.tamanho - self.raio - 0.5
        cx = min(max(x, self.raio - 0.5), limite)
        cy = min(max(y, self.raio - 0.5), limite)
        return (x - cx) ** 2 + (y - cy) ** 2 <= (self.raio - 0.5) ** 2

    def pixel(self, x, y):
        """BGRA, como o BMP do ICO espera."""
        if not self.dentro(x, y):
            return (0, 0, 0, 0)

        gx = x - self.margem
        gy = y - self.margem
        lado = len(GLIFO) * self.escala
        if 0 <= gx < lado and 0 <= gy < lado and GLIFO[gy // self.escala][gx // self.escala] == "1":
            return (255, 255, 255, 255)

        t = (x + y) / (2 * (self.tamanho - 1))
        r, g, b = (round(a + (c - a) * t) for a, c in zip(TEAL, NAVY))
        return (b, g, r, 255)

    def imagem(self):
        tamanho = self.tamanho
        xor = b"".join(
            bytes(self.pixel(x, y))
            for y in range(tamanho - 1, -1, -1)  # BMP é de baixo para cima
            for x in range(tamanho)
        )

        # Máscara AND: 1 bit por pixel (1 = transparente), linha com 4 bytes.
        and_mask = b""
        for y in range(tamanho - 1, -1, -1):
            bits = 0
            for x in range(tamanho):
                if self.pixel(x, y)[3] == 0:
                    bits |= 1 << (31 - x)
            and_mask += struct.pack(">I", bits)

        cabecalho = struct.pack(
            "<IiiHHIIiiII",
            40,                        # biSize
            tamanho,                   # biWidth
            tamanho * 2,               # biHeight (XOR + AND)
            1,                         # biPlanes
            32,                        # biBitCount
            0,                         # biCompression (BI_RGB)
            len(xor) + len(and_mask),  # biSizeImage
            0, 0, 0, 0,
        )
        return cabecalho + xor + and_mask


def montar_ico(tamanhos):
    diretorio = struct.pack("<HHH", 0, 1, len(tamanhos))
    entradas = b""
    corpos = b""
    offset = 6 + 16 * len(tamanhos)

    for tamanho in tamanhos:
        imagem = Desenho(tamanho).imagem()
        entradas += struct.pack("<BBBBHHII", tamanho, tamanho, 0, 0, 1, 32, len(imagem), offset)
        corpos += imagem
        offset += len(imagem)

    return diretorio + entradas + corpos


destino = pathlib.Path(__file__).resolve().parents[1] / "wwwroot" / "favicon.ico"
destino.write_bytes(montar_ico([32, 16]))
print(f"{destino} ({destino.stat().st_size} bytes)")
