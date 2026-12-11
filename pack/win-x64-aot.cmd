@echo off
rem Native AOT package of the Arazor demo for Windows x64. Works from cmd, PowerShell or a double-click.
rem
rem Needs on the Windows machine:
rem   - .NET 10 SDK
rem   - Visual Studio 2022 (Build Tools are enough) with the workload "Desktop development with C++"
rem     (provides link.exe and the Windows SDK that the native linker step uses)
rem
rem Native AOT cannot be cross-compiled from macOS or Linux, so the Windows binary is built here.
rem Result: dist\Arazor.Demo-win-x64-aot\  (Arazor.Demo.exe + native libraries, no .NET installation needed)

setlocal
cd /d "%~dp0.."

set OUT=dist\Arazor.Demo-win-x64-aot
if exist "%OUT%" rmdir /s /q "%OUT%"

dotnet publish demo\Arazor.Demo\Arazor.Demo.csproj -c Release -r win-x64 -p:PublishAot=true -p:ArazorHeadlessCheck=true -o "%OUT%"
if errorlevel 1 (
    echo.
    echo publish FAILED - see the messages above
    echo a missing C++ toolchain is the usual cause: install the VS 2022 workload "Desktop development with C++"
    exit /b 1
)

echo.
echo === --check: reactive core, expected "result: OK" ===
"%OUT%\Arazor.Demo.exe" --check
if errorlevel 1 (
    echo --check FAILED
    exit /b 1
)

echo.
echo === --check-ui: the whole UI without a window, expected 26 x [PASS] and "result: OK" ===
"%OUT%\Arazor.Demo.exe" --check-ui
if errorlevel 1 (
    echo --check-ui FAILED
    exit /b 1
)

rem The screenshot of the check and the debug symbols are not needed in the package.
del /q "%OUT%\arazor-aot.png" "%OUT%\*.pdb" 2>nul
copy /y pack\README-win-aot.txt "%OUT%\README.txt" >nul
if exist "%OUT%.zip" del /q "%OUT%.zip"
powershell -NoProfile -Command "Compress-Archive -Path '%OUT%' -DestinationPath '%OUT%.zip'"

echo.
echo OK: %OUT%.zip  (run %OUT%\Arazor.Demo.exe for the window)
exit /b 0
