@echo off
setlocal
cd /d "%~dp0"
set LOG=push-log.txt
echo === GumballZ iPhone FF - push len GitHub === > "%LOG%"
where git >nul 2>nul
if errorlevel 1 (
  echo Khong tim thay Git. Cai Git for Windows roi chay lai file nay.
  echo Khong tim thay Git. >> "%LOG%"
  pause
  exit /b 1
)
if not exist ".git" git init >> "%LOG%" 2>&1
git remote get-url origin >nul 2>nul
if errorlevel 1 (
  git remote add origin https://github.com/nughnguyen/GumbalLZ_PCM.git >> "%LOG%" 2>&1
) else (
  git remote set-url origin https://github.com/nughnguyen/GumbalLZ_PCM.git >> "%LOG%" 2>&1
)
git fetch origin main >> "%LOG%" 2>&1
if not errorlevel 1 (
  git reset --soft origin/main >> "%LOG%" 2>&1
)
git add -A >> "%LOG%" 2>&1
git commit -m "GumballZ iPhone FF v0.1.1: mirror USB + keymap FF" >> "%LOG%" 2>&1
git branch -M main >> "%LOG%" 2>&1
git push -u origin main >> "%LOG%" 2>&1
set RC=%errorlevel%
type "%LOG%"
echo.
if "%RC%"=="0" (
  echo PUSH THANH CONG. Vao GitHub tab Actions de xem build.
) else (
  echo PUSH THAT BAI, ma loi %RC%. Xem push-log.txt va gui Muse.
)
pause
exit /b %RC%
