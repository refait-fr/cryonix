@echo off
setlocal
cd /d "%~dp0"
title Cryonix - publier une mise a jour
if not exist "cle-mises-a-jour\prive.xml" (
  echo Cle introuvable : cle-mises-a-jour\prive.xml
  pause
  exit /b 1
)
if not exist "app\Cryonix.exe" (
  echo app\Cryonix.exe introuvable
  pause
  exit /b 1
)
echo Cette fenetre signe la version de app\Cryonix.exe et prepare les fichiers a poser sur GitHub.
echo.
set "NOTES="
set /p "NOTES=Ce qui change, en une phrase (Entree pour rien) : "
start "" "app\Cryonix.exe" --publier "%~dp0cle-mises-a-jour\prive.xml" "%~dp0a-publier" "%NOTES%"
