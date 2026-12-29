# Testa o MeuDeck.exe publicado em um Windows de verdade: firewall, chaves, HTTPS, painel, Spotify,
# troca de versão e janela. Precisa de um terminal de administrador, porque cria a regra do firewall
# sem o pedido do Windows.
param(
    [Parameter(Mandatory)] [string] $Exe,
    # O mesmo app com outro número de versão, para testar a atualização.
    [Parameter(Mandatory)] [string] $OtherVersion,
    # Pasta com o MeuDeck.FakePlayer publicado.
    [Parameter(Mandatory)] [string] $Players,
    [string] $Output = 'smoke'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Exe = (Resolve-Path $Exe).Path
$ruleName = 'MeuDeck (painel no celular)'
$data = Join-Path $env:APPDATA 'MeuDeck'
$Output = (New-Item -ItemType Directory -Force $Output).FullName

function Assert($condition, $message) {
    if (-not $condition) { throw "FALHOU: $message" }
    Write-Host "ok  $message"
}

function Wait-Until([scriptblock] $check, $what, $seconds = 30) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while (-not (& $check)) {
        if ((Get-Date) -gt $deadline) { throw "FALHOU: tempo esgotado esperando $what" }
        Start-Sleep -Milliseconds 250
    }
}

function Read-Log { Get-ChildItem "$data/logs/meudeck-*.log" -ErrorAction Ignore | Get-Content -Raw }

# O Windows identifica o player pelo nome do .exe: uma cópia chamada Spotify.exe se passa pelo Spotify.
function Start-FakePlayer($name) {
    Copy-Item "$Players/MeuDeck.FakePlayer.exe" "$Players/$name.exe" -Force
    Start-Process "$Players/$name.exe" -ArgumentList "`"$Output/$name.txt`""
}

try {
    # Duas vezes: a segunda precisa substituir a regra, não duplicar.
    foreach ($attempt in 1..2) {
        $helper = Start-Process $Exe -ArgumentList '--allow-firewall', '8443' -Wait -PassThru
        Assert ($helper.ExitCode -eq 0) "liberação no firewall, tentativa $attempt (código $($helper.ExitCode))"
    }
    $rule = @(Get-NetFirewallRule -DisplayName $ruleName)
    Assert ($rule.Count -eq 1) 'existe uma única regra'
    Assert ("$($rule[0].Direction) $($rule[0].Action) $($rule[0].Profile)" -eq 'Inbound Allow Private') 'a regra vale só para entrada em redes privadas'
    $port = $rule[0] | Get-NetFirewallPortFilter
    Assert ("$($port.Protocol) $($port.LocalPort)" -eq 'TCP 8443') 'a regra abre só a porta 8443'
    Assert (($rule[0] | Get-NetFirewallAddressFilter).RemoteAddress -eq 'LocalSubnet') 'a regra aceita só a sub-rede local'
    Assert (($rule[0] | Get-NetFirewallApplicationFilter).Program -eq $Exe) 'a regra vale só para este programa'

    Start-Process $Exe
    Wait-Until { (Read-Log) -match 'Servidor ligado em 0\.0\.0\.0:8443' } 'o servidor abrir para a rede'
    Assert ((Read-Log) -match 'Firewall na porta 8443: liberado') 'o app reconhece a própria regra'

    Start-Process $Exe -Wait
    Assert (@(Get-Process MeuDeck).Count -eq 1) 'abrir de novo não cria outra cópia'

    Start-FakePlayer 'Spotify'
    Wait-Until { (Read-Log) -match 'Spotify encontrado' } 'o app enxergar o Spotify'
    # Tocando por último, este vira a "sessão atual" do Windows: é a armadilha do teste.
    Start-FakePlayer 'Navegador'
    Wait-Until { (Read-Log) -match 'Navegador\.exe' } 'o app enxergar o outro player'

    Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
    $saved = Get-Content "$data/security.json" -Raw | ConvertFrom-Json
    $pin = [Text.Encoding]::ASCII.GetString([Security.Cryptography.ProtectedData]::Unprotect(
        [Convert]::FromBase64String($saved.protectedPin), $null, 'CurrentUser'))
    Assert ($pin -match '^\d{6}$') 'o PIN está criptografado com a conta do Windows'

    $env:MEUDECK_BROWSER = 'msedge'
    node "$PSScriptRoot/../panel/smoke.cjs" $pin
    Assert ($LASTEXITCODE -eq 0) 'um navegador pareia, conecta e usa os botões'

    $commands = @(Get-Content "$Output/Spotify.txt") -join ' '
    Assert ($commands -eq 'Next Pause Play Previous') "o Spotify recebeu cada comando uma vez ($commands)"
    Assert (-not (Test-Path "$Output/Navegador.txt")) 'o outro player não recebeu nenhum comando'
    Get-Process Spotify | Stop-Process
    Wait-Until { (Read-Log) -match 'Spotify não encontrado' } 'o app perceber que o Spotify fechou'
    Assert $true 'o app percebe quando o Spotify fecha'

    $old = (Get-Process MeuDeck).Id
    Start-Process (Resolve-Path $OtherVersion).Path
    Wait-Until { $running = @(Get-Process MeuDeck); $running.Count -eq 1 -and $running[0].Id -ne $old } 'a outra versão assumir'
    Start-Sleep 3
    $port = (Get-Content "$data/security.json" -Raw | ConvertFrom-Json).port
    Assert ($port -eq 8443) 'abrir outra versão fecha a antiga e mantém a porta'

    Assert (-not (Test-Path "$data/logs/falhas.txt")) 'nenhuma falha registrada pelo app'
}
finally {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = [Drawing.Bitmap]::new($screen.Width, $screen.Height)
    [Drawing.Graphics]::FromImage($image).CopyFromScreen($screen.Location, [Drawing.Point]::Empty, $screen.Size)
    $image.Save((Join-Path $Output 'janela.png'))

    Get-Process MeuDeck, Spotify, Navegador -ErrorAction Ignore | Stop-Process
    Copy-Item "$data/logs" $Output -Recurse -ErrorAction Ignore
    Get-NetFirewallRule -DisplayName $ruleName -ErrorAction Ignore | Remove-NetFirewallRule
}
