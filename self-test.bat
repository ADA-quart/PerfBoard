@echo off
start "" "%~dp0dist\PerfBoard.exe" --self-test
echo.
echo 已启动，会弹出管理员授权窗口，请点"是"。
echo 请先让游戏开着并停在游戏画面里，自检会自动去抓游戏的帧率。
echo 副屏面板会亮约 30 秒，然后程序自动退出。
echo 日志在 %LOCALAPPDATA%\PerfBoard\logs
pause
