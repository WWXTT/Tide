# ============================================================================
# 训练产物回拷：临时工程 -> 主工程
#
# 回拷内容：
#   - tide_rl\logs\<最新 run>\ —— best/last checkpoint + stats.jsonl
#   - tide_rl\exports\ —— 若曾在临时工程内导出过 onnx（可选）
#   - Assets\Art\AIModels\tide_policy* —— export_onnx 默认复制的部署产物（onnx+fixture 成对）
#   - tide_rl\card_identity_manifest.json —— 存档件随份覆盖。**P-1（2026-11-19）起身份下标是
#     SplitMix64 纯派生（OnnxTidePolicy/TideCardIndex 不读清单），同步它只为留档，不影响
#     训练/部署的身份一致性。**
#
# 之后在主工程 tide_rl 用 .venv-export 跑 export_onnx.py 完成部署导出。
# 训练在跑时禁止同步（manifest 仍会被写，整份覆盖易丢行）。
# ============================================================================

param(
    [string]$Main = "C:\Users\Administrator\Desktop\UnityProject\Tide",
    [string]$TrainRoot = "C:\UnityProject\Tide_train",
    [switch]$Force
)

$ErrorActionPreference = "Stop"

$running = Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" |
    Where-Object { $_.CommandLine -like "*$TrainRoot*" -and $_.CommandLine -like "*TideHeadlessServer*" }
if ($running) {
    Write-Error ("临时工程训练仍在跑（PID " + ($running.ProcessId -join ",") +
        "），manifest 会被并发写——先停训练再同步。")
    exit 1
}

# ---- 1) manifest（存档件随份覆盖；不参与身份/部署）----
$srcManifest = "$TrainRoot\tide_rl\card_identity_manifest.json"
$dstManifest = "$Main\tide_rl\card_identity_manifest.json"
if (Test-Path $srcManifest) {
    $srcCount = (Get-Content $srcManifest | Where-Object { $_ -match '^\d+ \d+$' }).Count
    $dstCount = 0
    if (Test-Path $dstManifest) {
        $dstCount = (Get-Content $dstManifest | Where-Object { $_ -match '^\d+ \d+$' }).Count
    }
    Write-Host "manifest（存档件）：训练侧 $srcCount 条 -> 主工程 $dstCount 条，整份覆盖；身份下标由派生式决定，不读此文件"
    if ($srcCount -lt $dstCount -and -not $Force) {
        Write-Warning ("训练侧条数少于主工程——影响仅限历史存档，不影响身份/加载（P-1 后清单不参与训练/导出）。" +
                      "确认要覆盖请加 -Force。")
        exit 1
    }
    Copy-Item $srcManifest $dstManifest -Force
    Write-Host "[OK] manifest 已覆盖"
}
else {
    Write-Warning "临时工程无 manifest（还没跑过训练？）"
}

# ---- 2) 最新训练 run ----
$logsDir = "$TrainRoot\tide_rl\logs"
if (Test-Path $logsDir) {
    $latest = Get-ChildItem $logsDir -Directory | Sort-Object Name -Descending | Select-Object -First 1
    if ($latest) {
        $dst = "$Main\tide_rl\logs\$($latest.Name)"
        New-Item -ItemType Directory -Force -Path $dst | Out-Null
        Copy-Item "$($latest.FullName)\*" $dst -Recurse -Force
        Write-Host "[OK] 已回拷 run：$($latest.Name) -> $dst"
    }
}

# ---- 3) exports（若在临时工程导出过）----
$srcExports = "$TrainRoot\tide_rl\exports"
if (Test-Path $srcExports) {
    New-Item -ItemType Directory -Force -Path "$Main\tide_rl\exports" | Out-Null
    Copy-Item "$srcExports\*" "$Main\tide_rl\exports" -Recurse -Force
    Write-Host "[OK] 已回拷 exports/"
}

# ---- 4) Assets\Art\AIModels 部署产物（若存在）----
$srcRes = "$TrainRoot\Assets\Art\AIModels"
if (Test-Path $srcRes) {
    Get-ChildItem $srcRes -Filter "tide_policy*" -File | ForEach-Object {
        New-Item -ItemType Directory -Force -Path "$Main\Assets\Art\AIModels" | Out-Null
        Copy-Item $_.FullName "$Main\Assets\Art\AIModels" -Force
        Write-Host "[OK] 已回拷 Art/AIModels：$($_.Name)"
    }
}

Write-Host "完成。建议随后在主工程 tide_rl 下用 .venv-export 跑 export_onnx.py 重新导出部署（manifest 已同步）。"
