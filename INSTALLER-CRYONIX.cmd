@echo off
rem Installateur de Cryonix. Telecharge Vodka 0.8.1, Cryonix et les composants chez leurs editeurs,
rem verifie chaque fichier, puis cree le raccourci. Relancable : les reglages et la partie sont gardes.
setlocal
title Installation de Cryonix
set "CRYONIX_CMD=%~f0"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -STA -ExecutionPolicy Bypass -Command "$t=[IO.File]::ReadAllText($env:CRYONIX_CMD,[Text.Encoding]::UTF8); & ([ScriptBlock]::Create($t.Substring($t.LastIndexOf('#POWER'+'SHELL#'))))"
set "CODE=%ERRORLEVEL%"
if not defined CRYONIX_AUTO pause
exit /b %CODE%
#POWERSHELL#
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 3072
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Auto     = [bool]$env:CRYONIX_AUTO
$VodkaUrl = 'https://github.com/skuza-oss/vodka/releases/download/v0.8.1/vodka-win64.zip'
$VodkaSha = 'e12bd35aa927ef22825e6ae130b85f83de66baf06bf6e869c755f0d3662de040'
$Repo     = 'https://github.com/refait-fr/cryonix/releases'
$Cle      = '<RSAKeyValue><Modulus>wJyuanlICC6lXWvMGUBUQVCddO6dZL1Lx053H/blaxVEQMvbFjsmVzt4YT51K/TTv+UW5BRBeeujzLcnrOU2BxQo2yWLUdVQArlnVsdQgPLWD7DZmbU2/2af2/x+alzWBr4HiS0T1aDSux7jS37m+MSF5XbL6tTmnfucBENGO1+oRPlvWxkJp9JmV1dCrfYssjnkQfiqyYs52aKr39cM0UOtIfxIg+yj65KvrxFfCaH6GfqgHf6fi38yo/ET960Jfd6P16+zLRhqYfsZFyvlsxqsHXq4ZYkul8pP4bCx/uwcwesol/mQ7vlOOHIp3WXLFKNZWRH62CMURiQGne+NixoePOb6AH5ceU76tJ6xx5aiS5csuR26NFs+T0scEWJzOxIqR2k44NKMViUTW1jpCSgZEXb0HFNFjA2mKKHXlSkzSMQiDXulO41mjGN4u1rzPzglWXmj873zwVzfggcme8Xo/i2667/B6j3PUblE+I8vkLrPhY/KsonIjiqt+a79</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>'
$Jeu      = 'game_scarlett_master.exe'

function Etape($n, $texte) { Write-Host ''; Write-Host "[$n/6] $texte" -ForegroundColor Cyan }
function Bien($texte) { Write-Host "      $texte" -ForegroundColor Green }
function Note($texte) { Write-Host "      $texte" -ForegroundColor Yellow }

function Sha($fichier) {
    $h = [Security.Cryptography.SHA256]::Create(); $s = [IO.File]::OpenRead($fichier)
    try { [BitConverter]::ToString($h.ComputeHash($s)).Replace('-', '').ToLowerInvariant() } finally { $s.Dispose(); $h.Dispose() }
}

function Prendre($url, $vers) {
    $curl = Join-Path $env:SystemRoot 'System32\curl.exe'
    if (Test-Path -LiteralPath $curl) {
        & $curl --location --fail --progress-bar --retry 3 --proto '=https' --proto-redir '=https' --output $vers $url
        if ($LASTEXITCODE -ne 0) { throw "Le téléchargement a échoué. Vérifie ta connexion, puis relance l'installateur. ($url)" }
    } else { Invoke-WebRequest -Uri $url -OutFile $vers -UseBasicParsing }
}

function Poser($source, $cible) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($cible)) | Out-Null
    Copy-Item -LiteralPath $source -Destination $cible -Force
}

function Trouver-Jeu($dossier) {
    if (-not $dossier) { return $null }
    if (Test-Path -LiteralPath (Join-Path $dossier $Jeu)) { return $dossier }
    $f = Get-ChildItem -LiteralPath $dossier -Filter $Jeu -Recurse -Depth 3 -File -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($f) { return $f.DirectoryName }
    return $null
}

$temp = Join-Path ([IO.Path]::GetTempPath()) ('cryonix-' + [guid]::NewGuid().ToString('N'))
try {
    Write-Host ''
    Write-Host '  INSTALLATION DE CRYONIX' -ForegroundColor White
    Write-Host "  Ne ferme pas cette fenêtre. Tout se fait tout seul, sauf le choix du dossier du jeu."
    if (-not [Environment]::Is64BitOperatingSystem) { throw 'Il faut un Windows 64 bits.' }
    if (Get-Process -Name 'vodka', 'vodka-launcher', 'Cryonix' -ErrorAction SilentlyContinue) { throw "Ferme le jeu, Vodka et Cryonix, puis relance l'installateur." }
    [IO.Directory]::CreateDirectory($temp) | Out-Null

    # ---- ou installer : a cote de vodka.exe si on y est deja, sinon C:\Vodka, sinon le disque le plus libre
    $ici = [IO.Path]::GetDirectoryName($env:CRYONIX_CMD)
    if ($env:CRYONIX_DEST) { $dest = $env:CRYONIX_DEST }
    elseif (Test-Path -LiteralPath (Join-Path $ici 'vodka.exe')) { $dest = $ici }
    elseif (Test-Path -LiteralPath 'C:\Vodka\vodka.exe') { $dest = 'C:\Vodka' }
    else {
        $disques = [IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady }
        $c = $disques | Where-Object { $_.Name -eq 'C:\' }
        if (-not $c -or $c.AvailableFreeSpace -lt 30GB) { $c = $disques | Sort-Object AvailableFreeSpace -Descending | Select-Object -First 1 }
        $dest = Join-Path $c.Name 'Vodka'
        if ($c.AvailableFreeSpace -lt 5GB) { throw 'Il ne reste pas assez de place sur le disque. Libère au moins 5 Go, puis relance.' }
    }
    [IO.Directory]::CreateDirectory($dest) | Out-Null
    Bien "Dossier d'installation : $dest"

    # ---- 1
    Etape 1 'Vodka'
    $marque = Join-Path $dest 'scripts\vodka-installe.txt'
    if ((Test-Path -LiteralPath $marque) -and (Get-Content -LiteralPath $marque -TotalCount 1) -eq $VodkaSha -and (Test-Path -LiteralPath (Join-Path $dest 'vodka.exe'))) { Bien 'Déjà installé.' }
    else {
        $zip = Join-Path $temp 'vodka.zip'
        Prendre $VodkaUrl $zip
        if ((Sha $zip) -ne $VodkaSha) { throw "Le fichier de Vodka n'est pas le bon. Rien n'a été installé." }
        $sorti = Join-Path $temp 'vodka'
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $sorti)
        Get-ChildItem -LiteralPath $sorti | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $dest -Recurse -Force }
        $portable = Join-Path $dest 'vodka-portable.txt'
        if (-not (Test-Path -LiteralPath $portable)) { [IO.File]::WriteAllText($portable, '') }
        [IO.File]::WriteAllText($marque, $VodkaSha)
        Bien 'Installé et vérifié.'
    }

    # ---- 2 : le manifeste est signe, chaque fichier est compare a son empreinte
    Etape 2 'Cryonix et son moteur'
    $mt = Join-Path $temp 'manifest.txt'; $ms = Join-Path $temp 'manifest.sig'
    Prendre "$Repo/latest/download/manifest.txt" $mt
    Prendre "$Repo/latest/download/manifest.sig" $ms
    $rsa = New-Object Security.Cryptography.RSACryptoServiceProvider
    $rsa.PersistKeyInCsp = $false
    $rsa.FromXmlString($Cle)
    $bon = $rsa.VerifyData([IO.File]::ReadAllBytes($mt), [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'), [Convert]::FromBase64String([IO.File]::ReadAllText($ms).Trim()))
    if (-not $bon) { throw "La signature de Cryonix est fausse. Arrêt par sécurité. Préviens Rida." }
    $lignes = [IO.File]::ReadAllText($mt) -split "`n"
    $version = ($lignes | Where-Object { $_ -match '^version \d+\.\d+\.\d+$' } | Select-Object -First 1).Substring(8).Trim()
    $permis = 'Cryonix.exe', 'vodka-081.exe', 'vodka-stable.exe', 'vodka-090.exe'
    foreach ($l in $lignes) {
        if ($l -notmatch '^(?:file|plus) (\S+) ([0-9a-f]{64}) (\d+)(?: (\d+\.\d+\.\d+))?\s*$') { continue }
        $nom = $Matches[1]; $empreinte = $Matches[2]; $de = if ($Matches[4]) { $Matches[4] } else { $version }
        if ($permis -notcontains $nom) { throw "Fichier inattendu : $nom" }
        $cible = Join-Path $dest $nom
        if ((Test-Path -LiteralPath $cible) -and (Sha $cible) -eq $empreinte) { Bien "$nom : déjà là."; continue }
        $recu = Join-Path $temp $nom
        Prendre "$Repo/download/v$de/$nom" $recu
        if ((Sha $recu) -ne $empreinte) { throw "$nom ne correspond pas à la signature. Il n'a pas été installé." }
        Poser $recu $cible
        Bien "$nom : installé et vérifié."
    }
    Bien "Cryonix $version"

    # ---- 3 : le script officiel de Vodka, chez NVIDIA, Microsoft, AMD, Intel, avec empreintes et signatures
    Etape 3 'DLSS et les composants graphiques (le plus long)'
    & (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dest 'scripts\get-runtimes.ps1') -Destination $dest -Components 'D3D12,DLSS,Streamline,FSR,XeSS,SDL3'
    if ($LASTEXITCODE -ne 0) { throw "Un composant ne s'est pas installé. Relance l'installateur : il reprendra où il s'est arrêté." }
    Bien 'Installés et vérifiés.'

    # ---- 4
    Etape 4 'Visual C++ de Microsoft'
    $manque = @('msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll' | Where-Object { -not (Test-Path -LiteralPath (Join-Path $env:SystemRoot "System32\$_")) })
    if ($manque.Count -eq 0) { Bien 'Déjà installé.' }
    else {
        $vc = Join-Path $temp 'vc_redist.x64.exe'
        Prendre 'https://aka.ms/vs/17/release/vc_redist.x64.exe' $vc
        $sig = Get-AuthenticodeSignature -LiteralPath $vc
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation(,|$)') { throw 'Visual C++ : signature de Microsoft invalide.' }
        Note 'Windows va demander une autorisation : clique sur Oui.'
        $p = Start-Process -FilePath $vc -ArgumentList '/install', '/passive', '/norestart' -Wait -PassThru
        if (@(0, 1638, 3010) -notcontains $p.ExitCode) { throw "Visual C++ ne s'est pas installé (code $($p.ExitCode))." }
        Bien 'Installé.'
    }

    # ---- 5
    Etape 5 'Le dossier du jeu'
    $ini = Join-Path $dest 'cryonix.ini'
    $texte = if (Test-Path -LiteralPath $ini) { [IO.File]::ReadAllText($ini) } else { "[cryonix]`r`nmoteur_081 = on`r`nprofile = equilibre`r`n" }
    $deja = if ($texte -match '(?m)^game_dir\s*=\s*(.+?)\s*$') { $Matches[1] } else { '' }
    $trouve = if ($deja -and (Test-Path -LiteralPath (Join-Path $deja $Jeu))) { $deja } elseif ($env:CRYONIX_JEU) { Trouver-Jeu $env:CRYONIX_JEU } else { $null }
    if (-not $trouve -and -not $Auto) {
        Add-Type -AssemblyName System.Windows.Forms
        for ($i = 0; $i -lt 3 -and -not $trouve; $i++) {
            Note "Une fenêtre s'ouvre : choisis le dossier de ton jeu. Si tu ne la vois pas, regarde derrière celle-ci."
            $f = New-Object Windows.Forms.FolderBrowserDialog
            $f.Description = "Choisis le dossier de ton jeu (il contient $Jeu)"
            $f.ShowNewFolderButton = $false
            $devant = New-Object Windows.Forms.Form -Property @{ TopMost = $true }
            $ok = $f.ShowDialog($devant); $devant.Dispose()
            if ($ok -ne 'OK') { break }
            $trouve = Trouver-Jeu $f.SelectedPath
            if (-not $trouve) { Note "Ce dossier ne contient pas $Jeu. Essaie encore." }
        }
    }
    if ($trouve) {
        if ($texte -match '(?m)^game_dir\s*=') { $lignesIni = $texte -split "`r?`n" | ForEach-Object { if ($_ -match '^game_dir\s*=') { "game_dir = $trouve" } else { $_ } }; $texte = $lignesIni -join "`r`n" }
        else { $texte = $texte.TrimEnd() + "`r`ngame_dir = $trouve`r`n" }
        Bien "Jeu trouvé : $trouve"
    } else { Note 'Pas de dossier choisi. Cryonix te le demandera avec le bouton « Choisir le jeu ».' }
    [IO.File]::WriteAllText($ini, $texte, (New-Object Text.UTF8Encoding $false))

    # ---- 6
    Etape 6 'Le raccourci'
    $exe = Join-Path $dest 'Cryonix.exe'
    $lien = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Cryonix.lnk'
    try {
        $s = (New-Object -ComObject WScript.Shell).CreateShortcut($lien)
        $s.TargetPath = $exe; $s.WorkingDirectory = $dest; $s.Save()
        Bien 'Cryonix est sur ton bureau.'
    } catch { Note "Raccourci impossible. Ouvre $exe." }

    $cartes = @(Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
    if (-not ($cartes -match 'RTX|GTX 16')) { Note "Carte graphique : $($cartes -join ', '). Cryonix est prévu pour les GeForce RTX et GTX 16." }
    Write-Host ''
    Write-Host '  C''EST FINI.' -ForegroundColor Green
    Write-Host '  Clique sur Jouer dans Cryonix. Le premier chargement est très long : attends la fin.'
    if (-not $Auto) { Start-Process -FilePath $exe -WorkingDirectory $dest }
    $code = 0
} catch {
    Write-Host ''
    Write-Host "  ARRÊT : $($_.Exception.Message)" -ForegroundColor Red
    Write-Host '  Envoie une photo de cette fenêtre à Rida.'
    $code = 1
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}
exit $code
