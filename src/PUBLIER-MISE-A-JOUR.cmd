@echo off
setlocal EnableExtensions EnableDelayedExpansion
cd /d "%~dp0"
title Cryonix - publier une mise a jour
chcp 65001 >nul
set "REPO=refait-fr/cryonix"
set "KEY=%~dp0cle-mises-a-jour\prive.xml"
set "NEW=%~dp0nouvelle-version\Cryonix.exe"
set "OUT=%~dp0a-publier"
if not exist "!KEY!" set "WHY=Cle introuvable : cle-mises-a-jour\prive.xml" & goto :fail
if not exist "!NEW!" set "WHY=Rien a publier : nouvelle-version\Cryonix.exe est absent" & goto :fail

rem ---- l'outil officiel de GitHub, une seule fois
call :findgh
if defined GH goto :login
echo Il manque GitHub CLI, l'outil officiel de GitHub.
choice /c ON /m "L'installer maintenant avec winget"
if errorlevel 2 set "WHY=GitHub CLI n'est pas installe" & goto :fail
winget install --id GitHub.cli -e --source winget
call :findgh
if not defined GH set "WHY=GitHub CLI n'est pas installe. Va sur https://cli.github.com puis relance ce fichier" & goto :fail

:login
"!GH!" auth status --hostname github.com >nul 2>&1
if not errorlevel 1 goto :sign
echo.
echo Connexion a GitHub, une seule fois : copie le code affiche, puis colle-le dans le navigateur.
"!GH!" auth login --hostname github.com --git-protocol https --web
if errorlevel 1 set "WHY=Connexion a GitHub impossible" & goto :fail

:sign
echo.
set "TXT=%~dp0nouvelle-version\titre.txt"
set "DESC=%~dp0nouvelle-version\description.md"
if not exist "!TXT!" set "WHY=nouvelle-version\titre.txt est absent" & goto :fail
if not exist "!DESC!" set "WHY=nouvelle-version\description.md est absent" & goto :fail
set "TITLE="
for /f "usebackq delims=" %%T in ("!TXT!") do if not defined TITLE set "TITLE=%%T"
echo Titre : !TITLE!
echo Signature...
if exist "!OUT!\version.txt" del "!OUT!\version.txt"
start "" /wait "!NEW!" --signer "!KEY!" "!OUT!" "%~dp0app" "@!TXT!"
if not exist "!OUT!\version.txt" (
  set "WHY=La signature a echoue"
  if exist "!OUT!\erreur.txt" type "!OUT!\erreur.txt"
  goto :fail
)
set /p V=<"!OUT!\version.txt"
set "DIR=!OUT!\v!V!"
"!GH!" release view "v!V!" --repo %REPO% >nul 2>&1
if not errorlevel 1 set "WHY=La version !V! est deja en ligne" & goto :fail

rem ---- licence GPL : le code source d'un moteur part avec lui. Celui de Cryonix est dans le depot.
if exist "!DIR!\vodka-081.exe" (
  echo Code source du moteur 0.8.1...
  tar.exe -a -c -f "!DIR!\code-source-moteur-081.zip" --exclude target --exclude node_modules source-081
  if errorlevel 1 set "WHY=Code source du moteur non compresse" & goto :fail
)
if exist "!DIR!\vodka-stable.exe" (
  echo Code source du moteur 0.7.5...
  tar.exe -a -c -f "!DIR!\code-source-moteur-075.zip" --exclude target --exclude node_modules source
  if errorlevel 1 set "WHY=Code source du moteur non compresse" & goto :fail
)

echo.
echo Cryonix !V! va etre publie pour tout le monde sur github.com/%REPO% :
dir /b "!DIR!"
echo.
choice /c ON /m "Publier"
if errorlevel 2 set "WHY=Annule, rien n'a ete publie" & goto :fail
set "FILES="
for %%F in ("!DIR!\*") do set "FILES=!FILES! "%%~fF""
"!GH!" release create "v!V!" !FILES! --repo %REPO% --target main --title "Cryonix !V! : !TITLE!" --notes-file "!DESC!" --latest
if errorlevel 1 set "WHY=GitHub a refuse la publication. Regarde le message au-dessus" & goto :fail
copy /y "!OUT!\derniere.txt" "%~dp0cle-mises-a-jour\derniere.txt" >nul
echo.
echo PUBLIE : Cryonix !V!. Il sera propose au prochain demarrage de Cryonix.
pause
exit /b 0

:findgh
set "GH="
for /f "delims=" %%G in ('where gh.exe 2^>nul') do if not defined GH set "GH=%%G"
if not defined GH if exist "%ProgramFiles%\GitHub CLI\gh.exe" set "GH=%ProgramFiles%\GitHub CLI\gh.exe"
exit /b 0

:fail
echo.
echo ARRET : !WHY!.
pause
exit /b 1
