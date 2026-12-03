

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BATCH="${1:-$ROOT/data/batch-sample.json}"
OUT="${2:-$ROOT/out.csv}"

cd "$ROOT"

echo "==> Building"
dotnet build DedupTool.slnx --nologo

echo "==> Testing"
dotnet test DedupTool.slnx --no-build --nologo --logger "console;verbosity=detailed"

echo "==> Running tool on $BATCH"
dotnet run --project src/DedupTool --no-build -- "$BATCH" "$OUT"

echo "==> Load file ($OUT)"
cat "$OUT"
