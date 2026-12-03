@echo off
rem ============================================================
rem run_distill.cmd - script-BC CLI launcher (collect / train / verify-shard)
rem
rem 2026-12-04: ygo-agent-main removed; PPO losses are local (tide_rl/ppo_losses.py),
rem so distill_student.py -> train_tide_complete no longer needs PYTHONPATH.
rem
rem usage (from tide_rl):
rem   run_distill.cmd collect --student-run logs\tide_ppo_simpleai_student__42__<ts> --games-per-deck 700
rem   run_distill.cmd train --shards logs\<student>\distill\round_1 --epochs 3
rem   run_distill.cmd --help
rem ASCII-only body on purpose (GBK codepage safety).
rem ============================================================
setlocal
cd /d "%~dp0"

set "PY=C:\Users\Administrator\AppData\Local\Programs\Python\Python314\python.exe"
if not exist "%PY%" set "PY=python"

set "PYTHONIOENCODING=utf-8"
"%PY%" distill_student.py %*
exit /b %ERRORLEVEL%
