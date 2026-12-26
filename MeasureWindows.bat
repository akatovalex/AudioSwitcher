@echo off
setlocal
pushd "%~dp0" || exit /b 1
if /I "%~1"=="process" goto sample
dotnet run --project checks\Wpf\WpfSmoke.csproj -c Release -- --windows-lab %*
goto finish
:sample
dotnet run --project checks\AudioSwitch.Checks.csproj -c Release -- %*
:finish
set "rc=%ERRORLEVEL%"
popd
exit /b %rc%
