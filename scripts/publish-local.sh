#!/usr/bin/env bash
set -euo pipefail

# Empacota o VélionOS como binário local autocontido (single-file) com VelionLocalDefault=true.
# Uso: ./scripts/publish-local.sh [linux-x64|win-x64|osx-arm64|all]

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
PROJECT_FILE="$ROOT_DIR/GestPro.csproj"
OUTPUT_BASE="$ROOT_DIR/artifacts/local"
TARGET_RID="${1:-all}"

SUPPORTED_RIDS=("linux-x64" "win-x64" "osx-arm64")

case "$TARGET_RID" in
  all)
    RIDS=("${SUPPORTED_RIDS[@]}")
    ;;
  linux-x64|win-x64|osx-arm64)
    RIDS=("$TARGET_RID")
    ;;
  *)
    echo "RID inválido: '$TARGET_RID'. Use: linux-x64, win-x64, osx-arm64 ou all." >&2
    exit 1
    ;;
esac

if ! command -v dotnet >/dev/null 2>&1; then
  echo "Erro: dotnet CLI não encontrado no PATH." >&2
  exit 1
fi

if ! command -v npm >/dev/null 2>&1; then
  echo "Erro: npm não encontrado no PATH (necessário para compilar o Tailwind CSS)." >&2
  exit 1
fi

if [[ ! -x "$SCRIPT_DIR/publish-local.sh" ]]; then
  chmod +x "$SCRIPT_DIR/publish-local.sh"
fi

echo "==> Compilando Tailwind CSS..."
cd "$ROOT_DIR"
if [[ ! -d "$ROOT_DIR/node_modules" ]]; then
  npm ci
fi
npm run build

for rid in "${RIDS[@]}"; do
  out_dir="$OUTPUT_BASE/$rid"
  echo "==> Publicando binário local para $rid em $out_dir..."
  rm -rf "$out_dir"
  dotnet publish "$PROJECT_FILE" \
    -c Release \
    -r "$rid" \
    --self-contained true \
    -p:VelionLocalDefault=true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -o "$out_dir"

  if [[ "$rid" != "win-x64" ]]; then
    bin_path="$out_dir/GestPro"
    if [[ -f "$bin_path" ]]; then
      chmod +x "$bin_path"
      if [[ ! -x "$bin_path" ]]; then
        echo "Erro: falha ao garantir permissão de execução em $bin_path." >&2
        exit 1
      fi
    fi
  fi
done

echo "==> Publicação concluída com sucesso em $OUTPUT_BASE"
