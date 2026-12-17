@echo off
rem Builds WinTweaker and starts it. Double-click this file.
rem Note: keep the project in a short folder path (for example C:\Dev\WinTweaker).
rem The WinUI XAML compiler fails without a clear message when the full path is very long.
cd /d "%~dp0"
dotnet build WinTweaker\WinTweaker.csproj -c Debug -p:Platform=x64 -nologo -v:m
if errorlevel 1 (
  echo.
  echo Build failed. See the messages above.
  pause
  exit /b 1
)
start "" "WinTweaker\bin\x64\Debug\net10.0-windows10.0.19041.0\WinTweaker.exe"
