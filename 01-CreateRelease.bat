@echo off

SET NAME=OcbStartupOptimizer

if not exist build\ (
  mkdir build || goto :failure
)

if exist build\%NAME%\ (
  echo remove existing directory
  rmdir build\%NAME% /S /Q || goto :failure
)

mkdir build\%NAME% || goto :failure

SET VERSION=snapshot

if not "%1"=="" (
  SET VERSION=%1
)

echo create %VERSION%

xcopy *.xml build\%NAME%\ /Y || goto :failure
xcopy *.md build\%NAME%\ /Y || goto :failure
xcopy *.dll build\%NAME%\ /Y || goto :failure
xcopy libs\*.dll build\%NAME%\ /Y || goto :failure

pushd build || goto :failure
echo Packaging %NAME%-%VERSION%-V3.4.zip
powershell -NoProfile -NonInteractive -Command "Compress-Archive -LiteralPath '%NAME%' -DestinationPath '%NAME%-%VERSION%-V3.4.zip' -Force -ErrorAction Stop"
SET RV=%ERRORLEVEL%
popd
if not "%RV%"=="0" echo Failed to create release archive.
goto :finish

:failure
echo Failed to stage release files.
SET RV=1

:finish
if not defined CI pause
exit /B %RV%
