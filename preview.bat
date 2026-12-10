@echo off
rem 生成副屏面板的预览图：不需要管理员权限、不需要开游戏，双击就能看效果。
rem 可选参数：--style gauge^|terminal  --width 像素  --height 像素  --out 路径
cd /d "%~dp0"
"%USERPROFILE%\.dotnet\dotnet.exe" build src\PerfBoard.Preview\PerfBoard.Preview.csproj -c Release -v quiet --nologo
if errorlevel 1 exit /b 1
"%USERPROFILE%\.dotnet\dotnet.exe" src\PerfBoard.Preview\bin\Release\net8.0-windows\PerfBoard.Preview.dll --style gauge --out "%~dp0preview.png" %*
start "" "%~dp0preview.png"
