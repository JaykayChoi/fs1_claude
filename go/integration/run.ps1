# Integration test runner — Windows.
#
# 매번 `go test` 가 만드는 임시 test binary (`%TEMP%\go-buildXXX\b001\integration.test.exe`)
# 가 다른 경로라 Windows 방화벽이 매 실행마다 prompt 띄움. 본 script 는 fixed
# 경로 (`.bin\integration.test.exe`) 에 test binary 를 빌드한 뒤 그 .exe 를 직접
# 실행 — 한 번 허용하면 다음부터 조용.
#
# 사용:
#   go\integration\run.ps1                      # 모든 시나리오
#   go\integration\run.ps1 -Run TestA1          # 특정 시나리오만 (regex)
#   go\integration\run.ps1 -Run TestA1 -V       # verbose
#
# 자식 server binary (lobbyd/pushd/gatewayd/realmd) 는 harness/binary.go 가
# 같은 `.bin\` 영역에 고정 빌드 — 함께 한 번만 방화벽 허용하면 됨.

param(
    [string]$Run = "",
    [switch]$V,
    # 전체 스위트(-Run 미지정)의 누적 실행시간이 늘어 -test.timeout 기본을 900s 로
    # 둔다. 이건 안전망 데드라인일 뿐이며 개별 -Run 실행에는 영향 없음.
    [int]$TimeoutSec = 900
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $here "..\..")
$binDir = Join-Path $here ".bin"
$testExe = Join-Path $binDir "integration.test.exe"

if (-not (Test-Path $binDir)) {
    New-Item -ItemType Directory -Path $binDir | Out-Null
}

# BUILD from the go module root (`./integration/` is module-relative).
Push-Location (Join-Path $repoRoot "go")
try {
    Write-Host "[run.ps1] building integration test binary -> $testExe"
    & go test -tags integration -c -o $testExe ./integration/
    if ($LASTEXITCODE -ne 0) {
        throw "go test -c failed"
    }
}
finally {
    Pop-Location
}

# Go testing flags 는 boolean 에 명시 false 값 받지 않음 — V 가 set 일 때만 `-test.v=true` 추가.
$args = @("-test.timeout=${TimeoutSec}s", "-test.count=1")
if ($V.IsPresent) {
    $args += "-test.v=true"
}
if ($Run -ne "") {
    $args += "-test.run=$Run"
}

# RUN the test binary from the integration dir ($here = go\integration), NOT the go module root.
# The test PROCESS loads CMS via the default `../cms/data` and reads `../lobbyd/config/default_cvar.yml`
# (j1/j2 fast-cron writers) — both relative paths resolve only when cwd is a direct child of `go\`
# (i.e. go\integration). Running from `go\` made every scenario fail at cms.Init. The spawned server
# binaries set their own cwd (harness/binary.go), so they are unaffected by this.
Push-Location $here
try {
    Write-Host "[run.ps1] running: $testExe $args"
    # Windows PowerShell 5.1: native exe 가 stderr 에 한 줄만 써도 $ErrorActionPreference="Stop"
    # 이 NativeCommandError 로 throw. test binary 가 server log 를 stderr 로 흘리므로 native call
    # 동안만 Continue 로 토글, exit code 로 판단.
    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $testExe @args
    }
    finally {
        $ErrorActionPreference = $prev
    }
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
