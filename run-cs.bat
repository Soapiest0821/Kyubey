@echo off
rem Launch the C# version. Always rebuilds (a few seconds when nothing changed), then starts the exe.
rem Double-click run-cs.vbs instead to launch without a console window.
rem If the build fails, an older exe (if any) still starts and the exit code is passed on for the vbs to report.
rem (Comments are English: cmd reads .bat files in the ANSI code page and chokes on UTF-8 Korean.)
cd /d "%~dp0"

set "DOTNET=dotnet"
where dotnet >nul 2>&1 || set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"

set "EXE=%~dp0dotnet\Kyubey\bin\Release\net10.0-windows\Kyubey.exe"

"%DOTNET%" build "%~dp0dotnet\Kyubey\Kyubey.csproj" -c Release -nologo -v q > "%~dp0dotnet\build.log" 2>&1
set "CODE=%ERRORLEVEL%"

if exist "%EXE%" start "" "%EXE%"
exit /b %CODE%
