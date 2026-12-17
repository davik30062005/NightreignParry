@echo off
title AutoParry Nightreign (F10 bat/tat, F5 doi khien, F6/F7 lech, F9 quet lai)
echo Chi dung OFFLINE (EAC tat). Chi parry ke dich dang LOCK-ON va dung gan (max_parry_distance trong Release\config.json).
if not exist "%~dp0Release\AutoParry.exe" (
    echo.
    echo [LOI] Khong co "%~dp0Release\AutoParry.exe".
    echo  - Neu tai bang "Download ZIP": file exe KHONG nam trong code. Tai ban chay duoc tai
    echo    https://github.com/davik30062005/NightreignParry/releases/latest
    echo  - Hoac tu build: cai .NET 10 SDK roi chay build.bat
    echo  - Neu da co exe ma van mat: Windows Defender da xoa, xem Windows Security ^> Protection history
    echo.
    pause
    exit /b 1
)
"%~dp0Release\AutoParry.exe" %*
pause
