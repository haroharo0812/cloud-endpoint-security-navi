@echo off
rem クラウド接続セキュリティナビ を起動する。dist が無ければ発行してから起動する。
chcp 65001 >nul
pushd "%~dp0"
if not exist "dist\CloudSecNavi.exe" (
  echo dist が無いので発行します...
  dotnet publish src\CloudSecNavi.App -c Release -o dist -nologo -v:q || pause
)
start "" "dist\CloudSecNavi.exe"
popd
