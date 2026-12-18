@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "GIT_PAGER=cat"
dotnet run --project eng\Release.csproj -c Release -- build
set "rc=%ERRORLEVEL%"
popd
exit /b %rc%
