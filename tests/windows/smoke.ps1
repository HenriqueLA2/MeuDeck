# Testa o MeuDeck.exe publicado em um Windows de verdade: firewall, chaves, HTTPS, painel e janela.
# Precisa de um terminal de administrador, porque cria a regra do firewall sem o pedido do Windows.
param(
    [Parameter(Mandatory)] [string] $Exe,
    [string] $Output = 'smoke'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Exe = (Resolve-Path $Exe).Path
$ruleName = 'MeuDeck (painel no celular)'
$data = Join-Path $env:APPDATA 'MeuDeck'
New-Item -ItemType Directory -Force $Output | Out-Null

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

    Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
    $saved = Get-Content "$data/security.json" -Raw | ConvertFrom-Json
    $pin = [Text.Encoding]::ASCII.GetString([Security.Cryptography.ProtectedData]::Unprotect(
        [Convert]::FromBase64String($saved.protectedPin), $null, 'CurrentUser'))
    Assert ($pin -match '^\d{6}$') 'o PIN está criptografado com a conta do Windows'

    $env:MEUDECK_BROWSER = 'msedge'
    node "$PSScriptRoot/../panel/smoke.cjs" $pin
    Assert ($LASTEXITCODE -eq 0) 'um navegador pareia, conecta e aciona o botão de teste'

    Assert (-not (Test-Path "$data/logs/falhas.txt")) 'nenhuma falha registrada pelo app'
}
finally {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = [Drawing.Bitmap]::new($screen.Width, $screen.Height)
    [Drawing.Graphics]::FromImage($image).CopyFromScreen($screen.Location, [Drawing.Point]::Empty, $screen.Size)
    $image.Save((Join-Path (Resolve-Path $Output) 'janela.png'))

    Get-Process MeuDeck -ErrorAction Ignore | Stop-Process
    Copy-Item "$data/logs" $Output -Recurse -ErrorAction Ignore
    Get-NetFirewallRule -DisplayName $ruleName -ErrorAction Ignore | Remove-NetFirewallRule
}
