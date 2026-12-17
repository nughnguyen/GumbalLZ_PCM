@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
echo ============================================
echo  Build GumballZ iPhone FF (Windows x64)
echo  Log ghi vao build-log.txt
echo ============================================
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build.ps1" %* > "%~dp0build-log.txt" 2>&1
set BUILD_EXIT=%ERRORLEVEL%
type "%~dp0build-log.txt"
echo.
if %BUILD_EXIT% NEQ 0 (
  echo BUILD LOI, ma %BUILD_EXIT%. Xem build-log.txt o tren de biet loi o buoc nao.
) else (
  echo BUILD XONG. Mo thu muc outputs\GumballZ-iPhone-FF-win-x64 va chay GumballZ-iPhone-FF.exe
)
echo.
pause
endlocal
