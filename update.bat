@echo off
setlocal EnableDelayedExpansion
cd /d "%~dp0"

echo.
echo  PerfBoard 更新
echo  --------------------------------------------------

echo  等待 PerfBoard 退出...
:wait
tasklist /FI "IMAGENAME eq PerfBoard.exe" /NH 2>nul | find /I "PerfBoard.exe" >nul
if errorlevel 1 goto copy
timeout /t 1 /nobreak >nul
goto wait

:copy
echo  正在覆盖 dist...
xcopy /Y /E /I /Q /R ".tmp\publish\*" "dist\" >nul 2>&1

echo  校验主程序文件...
set /a bad=0
for %%F in (PerfBoard.dll PerfBoard.exe PerfBoard.pdb) do (
  if exist "dist\%%F" (
    for %%A in (".tmp\publish\%%F") do set /a src=%%~zA
    for %%B in ("dist\%%F") do set /a dst=%%~zB
    if !src! NEQ !dst! (
      echo    [失败] %%F 大小不一致: !src! vs !dst!
      set /a bad=1
    ) else (
      echo    [OK] %%F
    )
  ) else (
    echo    [失败] dist\%%F 不存在
    set /a bad=1
  )
)

if !bad! EQU 1 (
  echo.
  echo  更新失败。请确认任务管理器里没有 PerfBoard 进程，再试一次。
  echo.
  pause
  exit /b 1
)

echo.
echo  更新完成。
echo.
start "" "%~dp0dist\PerfBoard.exe"
exit /b 0
