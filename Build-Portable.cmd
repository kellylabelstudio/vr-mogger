@echo off
setlocal
pushd "%~dp0" || exit /b 1
echo Building VR Mogger and checking the Windows dashboard and display sessions...
powershell.exe -NoLogo -NoProfile -File ".\build.ps1"
if errorlevel 1 (
  echo.
  echo Build stopped. See the error above. No app has been launched.
  popd
  pause
  exit /b 1
)
echo.
echo Build and tests passed. Open the portable ZIP in the dist folder.
start "" explorer.exe "%CD%\dist"
popd
endlocal
