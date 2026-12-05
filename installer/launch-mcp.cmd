@echo off
setlocal DisableDelayedExpansion
set "payload="
set /p "payload="<"%~dp0current.txt"
if not defined payload exit /b 1
"%~dp0versions\%payload%\Yiye.Mcp.exe" %*
exit /b %errorlevel%
