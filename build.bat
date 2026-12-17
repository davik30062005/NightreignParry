@echo off
rem Build AutoParry.exe vao thu muc Release (can .NET 10 SDK). Khong ghi de Release\config.json.
cd /d "%~dp0"
where dotnet >nul 2>nul || (echo [LOI] Chua cai .NET 10 SDK: https://dotnet.microsoft.com/download & pause & exit /b 1)
dotnet publish AutoParry -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o Release
if errorlevel 1 (echo. & echo [LOI] Build that bai, xem loi o tren. & pause & exit /b 1)
del /q Release\*.pdb 2>nul
echo.
echo Xong: Release\AutoParry.exe. Chay AutoParry.bat de dung.
pause
