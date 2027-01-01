#!/usr/bin/env bash
# EN: Build per-TFM NuGet packages whose major version mirrors the target framework.
#     Library + CLI ship in lockstep. Output goes to ./out/.
# TR: Major sürümü hedef framework'ü yansıtan TFM-bazlı NuGet paketlerini üretir.
#     Library + CLI lockstep yayınlanır. Çıktı ./out/ klasörüne yazılır.
#
# Usage:
#   scripts/pack-all.sh                          # default minor.patch (.0.0)
#   scripts/pack-all.sh --minor 2 --patch 0      # produce 8.2.0 / 9.2.0 / 10.2.0 / 11.2.0
#   scripts/pack-all.sh --line net8 --minor 2 --patch 1   # only 8.2.1 (hotfix)

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/out"
PROJECTS=(
    "$ROOT/src/Configurite/Configurite.csproj"
    "$ROOT/src/Configurite.Cli/Configurite.Cli.csproj"
    "$ROOT/src/Configurite.AdminUI/Configurite.AdminUI.csproj"
    "$ROOT/src/Configurite.Postgres/Configurite.Postgres.csproj"
)

MINOR="0"
PATCH="0"
LINE="all"   # all | net8 | net9 | net10 | net11

while [[ $# -gt 0 ]]; do
    case "$1" in
        --minor) MINOR="$2"; shift 2 ;;
        --patch) PATCH="$2"; shift 2 ;;
        --line)  LINE="$2";  shift 2 ;;
        --help|-h)
            grep -E "^# " "$0" | head -10
            exit 0 ;;
        *) echo "unknown option: $1" >&2; exit 2 ;;
    esac
done

mkdir -p "$OUT"
rm -f "$OUT"/*.nupkg "$OUT"/*.snupkg "$OUT"/*.cdx.json

pack() {
    local tfm="$1"
    local major="$2"
    local version="$major.$MINOR.$PATCH"

    echo "==> Packing for $tfm @ $version"

    # EN: Packing restores for a single framework, which would rewrite packages.lock.json.
    #     That restore keeps its own throwaway lock file under obj/ instead.
    # TR: Paketleme tek framework için geri yükleme yapar ve packages.lock.json'ı yeniden
    #     yazardı. Bu yüzden o geri yükleme obj/ altında kendi geçici kilidini tutar.
    local project
    for project in "${PROJECTS[@]}"; do
        dotnet pack "$project" -c Release -o "$OUT" --nologo \
            -p:TargetFrameworks="$tfm" \
            -p:Version="$version" \
            -p:NuGetLockFilePath="obj/pack.$tfm.lock.json" \
            -p:IncludeSymbols=true
    done
}

# EN: Check every package against the committed lock files first. The pack restores below then
#     take the same, already verified packages from the local cache.
# TR: Önce her paketi commit'lenmiş kilit dosyalarına karşı doğrula. Aşağıdaki paketleme geri
#     yüklemeleri, doğrulanmış aynı paketleri yerel önbellekten alır.
echo "==> Verifying packages against packages.lock.json"
for project in "${PROJECTS[@]}"; do
    dotnet restore "$project" --locked-mode --nologo
done

case "$LINE" in
    all)
        pack "net8.0"  "8"
        pack "net9.0"  "9"
        pack "net10.0" "10"
        pack "net11.0" "11"
        ;;
    net8)  pack "net8.0"  "8"  ;;
    net9)  pack "net9.0"  "9"  ;;
    net10) pack "net10.0" "10" ;;
    net11) pack "net11.0" "11" ;;
    *) echo "unknown line: $LINE (use all|net8|net9|net10|net11)" >&2; exit 2 ;;
esac

# EN: A bill of materials for each package; stops if it does not match what was packed.
# TR: Her paket için malzeme listesi; paketlenenle uyuşmazsa durur.
echo ""
echo "==> Writing SBOM files"
python3 "$ROOT/scripts/make-sbom.py" "$OUT"

echo ""
echo "==> Output:"
ls -lh "$OUT"
