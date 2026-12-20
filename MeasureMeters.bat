@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet run --project checks\Wpf\WpfSmoke.csproj -c Release -- --perf
set "rc=%ERRORLEVEL%"
popd
exit /b %rc%
