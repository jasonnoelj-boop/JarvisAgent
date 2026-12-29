@echo off
cd /d "%~dp0"
set "APP=%LOCALAPPDATA%\Jarvis"
taskkill /f /im JarvisAgent.exe >nul 2>&1
timeout /t 1 /nobreak >nul
dotnet publish JarvisAgent.csproj -c Release -o "%APP%"
if errorlevel 1 (
  echo.
  echo Build failed. Take a screenshot of this window.
  pause
  exit /b 1
)
if exist "bin\Debug\net8.0-windows\ggml-small.bin" if not exist "%APP%\ggml-small.bin" copy "bin\Debug\net8.0-windows\ggml-small.bin" "%APP%" >nul
if exist "bin\Debug\net8.0-windows\memory.txt" if not exist "%APP%\memory.txt" copy "bin\Debug\net8.0-windows\memory.txt" "%APP%" >nul
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop')+'\Jarvis.lnk'); $s.TargetPath=$env:APP+'\JarvisAgent.exe'; $s.WorkingDirectory=$env:APP; $s.Save()"
echo.
echo Done. Open Jarvis from your Desktop.
pause
