@echo off
chcp 65001 >nul
setlocal

rem ANCADLandscape: removes the per-user installation made by install.cmd.

set "TARGET=%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle"

if not exist "%TARGET%" (
    echo ANCADLandscape не установлен: папка %TARGET% не найдена.
    pause
    exit /b 0
)

rmdir /s /q "%TARGET%"
if exist "%TARGET%" (
    echo Не удалось удалить %TARGET%. Закройте AutoCAD и запустите uninstall.cmd снова.
    pause
    exit /b 1
)

echo Удалено: %TARGET%
echo Готово.
pause
exit /b 0
