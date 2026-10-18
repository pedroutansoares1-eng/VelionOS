#!/usr/bin/env python3
"""Resumo e piso de cobertura de testes.

Lê o relatório `cobertura.xml` gerado pelo coverlet e falha (exit 1) se a
cobertura de linhas ficar abaixo do piso. O piso é um ratchet: deve subir
conforme novos testes entram e nunca deixar a cobertura cair sem que alguém
perceba.

Pode ser sobrescrito via variável de ambiente MIN_LINE_RATE (percentual).

Histórico do ratchet (linhas medidas no momento do ajuste):
- 55 -> 56  (Fase 13, unicidade normalizada)
- 56 -> 84  (Fase 14, cobertura dos controllers de negócio: 85,7%)
"""
import glob
import os
import sys
import xml.etree.ElementTree as ET

MIN_LINE_RATE = float(os.environ.get("MIN_LINE_RATE", "84"))
PATTERN = "GestPro.Tests/TestResults/*/coverage.cobertura.xml"


def newest_report() -> str | None:
    files = glob.glob(PATTERN)
    return max(files, key=os.path.getmtime) if files else None


def main() -> int:
    path = newest_report()
    if path is None:
        print("ERRO: relatório de cobertura não encontrado.", file=sys.stderr)
        return 1

    root = ET.parse(path).getroot()
    line_rate = float(root.get("line-rate", "0")) * 100
    branch_rate = float(root.get("branch-rate", "0")) * 100

    print(f"Cobertura de linhas: {line_rate:.1f}%  ({root.get('lines-covered')}/{root.get('lines-valid')})")
    print(f"Cobertura de ramos:  {branch_rate:.1f}%  ({root.get('branches-covered')}/{root.get('branches-valid')})")
    print(f"Piso configurado:    {MIN_LINE_RATE:.1f}%")

    if line_rate + 1e-9 < MIN_LINE_RATE:
        print(f"FALHA: cobertura {line_rate:.1f}% abaixo do piso {MIN_LINE_RATE:.1f}%.", file=sys.stderr)
        return 1

    print("OK: cobertura acima do piso.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
