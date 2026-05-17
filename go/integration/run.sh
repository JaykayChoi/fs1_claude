#!/usr/bin/env bash
# Integration test runner — Unix.
#
# `go test` 의 임시 test binary 경로 (`/tmp/go-build.../integration.test`) 가
# 매번 달라 Linux 환경에서는 방화벽 prompt 가 없지만 일관성을 위해 Windows
# `run.ps1` 와 같은 구조 유지. 자식 server binary 와 같은 `.bin/` 영역 사용.
#
# 사용:
#   go/integration/run.sh                       # 모든 시나리오
#   go/integration/run.sh -run TestA1           # 특정 시나리오만 (regex)
#   go/integration/run.sh -run TestA1 -v        # verbose

set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo_root="$(cd "$here/../.." && pwd)"
bin_dir="$here/.bin"
test_exe="$bin_dir/integration.test"

mkdir -p "$bin_dir"

echo "[run.sh] building integration test binary -> $test_exe"
(cd "$repo_root/go" && go test -tags integration -c -o "$test_exe" ./integration/)

extra=("-test.timeout=${TIMEOUT_SEC:-300}s" "-test.count=1")
for arg in "$@"; do
    case "$arg" in
        -run|--run)
            shift; extra+=("-test.run=$1"); shift
            ;;
        -run=*) extra+=("-test.run=${arg#*=}"); shift ;;
        -v|--v) extra+=("-test.v=true"); shift ;;
        *) extra+=("$arg"); shift ;;
    esac
done

echo "[run.sh] running: $test_exe ${extra[*]}"
exec "$test_exe" "${extra[@]}"
