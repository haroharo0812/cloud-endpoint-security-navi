@echo off
rem 画面を開かずに、情報源を手動でダウンロードする (自動実行には登録しない)。
rem   使い方: 手動ダウンロード.cmd file|sql|both [sec|news|ip|page|feeds|all]
chcp 65001 >nul
pushd "%~dp0"
if "%~1"=="" (
  echo 使い方: %~nx0 file^|sql^|both [sec^|news^|ip^|page^|feeds^|all]
  popd
  exit /b 1
)
set GROUP=%~2
if "%GROUP%"=="" set GROUP=feeds
if not exist "dist\CloudSecNavi.exe" dotnet publish src\CloudSecNavi.App -c Release -o dist -nologo -v:q
"dist\CloudSecNavi.exe" --download %1 --group %GROUP% > "%TEMP%\CloudSecNavi-download.txt" 2>&1
type "%TEMP%\CloudSecNavi-download.txt"
popd
pause
