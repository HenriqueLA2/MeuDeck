# Usa o MeuDeck.exe publicado em um Windows de verdade, como uma pessoa usaria: permite a rede pela
# janela, pareia um navegador, controla um player de mentira e troca de versão. Precisa de um terminal
# de administrador, para o Windows não parar no pedido de permissão do firewall.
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
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData

$Exe = (Resolve-Path $Exe).Path
$OtherVersion = (Resolve-Path $OtherVersion).Path
$Output = (New-Item -ItemType Directory -Force $Output).FullName
$ruleName = 'MeuDeck (painel no celular)'
$data = Join-Path $env:APPDATA 'MeuDeck'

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

# De onde o servidor aceita conexões: 127.0.0.1 é só este PC; 0.0.0.0 é a rede.
function Get-Reach {
    @(Get-NetTCPConnection -LocalPort 8443 -State Listen -ErrorAction Ignore | ForEach-Object LocalAddress) -join ','
}

function Wait-Reach($address, $what) { Wait-Until { (Get-Reach) -eq $address } $what }

# Quem chama usa @(): em PowerShell, uma lista vazia deixa de ser lista ao sair da função.
function Get-Rules { Get-NetFirewallRule -DisplayName $ruleName -ErrorAction Ignore }

function Find-InWindow($name) {
    $byName = { param($text) [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $text) }
    $window = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', (& $byName 'MeuDeck'))
    if ($window) { $window.FindFirst('Descendants', (& $byName $name)) }
}

function Invoke-InWindow($name) {
    Wait-Until { Find-InWindow $name } "`"$name`" aparecer na janela"
    $element = Find-InWindow $name
    $canInvoke = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::IsInvokePatternAvailableProperty, $true)
    $target = $element.FindFirst('Subtree', $canInvoke)
    $target.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Save-Screen($name) {
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = [Drawing.Bitmap]::new($screen.Width, $screen.Height)
    [Drawing.Graphics]::FromImage($image).CopyFromScreen($screen.Location, [Drawing.Point]::Empty, $screen.Size)
    $image.Save((Join-Path $Output "$name.png"))
}

# O Windows identifica o player pelo nome do .exe: uma cópia chamada Spotify.exe se passa pelo Spotify.
function Start-FakePlayer($name) {
    Copy-Item "$Players/MeuDeck.FakePlayer.exe" "$Players/$name.exe" -Force
    Start-Process "$Players/$name.exe" -ArgumentList "`"$Output/$name.txt`""
}

try {
    # ---------- permissão da rede e do firewall ----------
    $connection = Get-NetConnectionProfile | Select-Object -First 1
    Assert ($connection.NetworkCategory -eq 'Public') "o teste começa em uma rede pública ($($connection.Name))"

    Start-Process $Exe
    Wait-Reach '127.0.0.1' 'o servidor ligar'
    Wait-Until { Find-InWindow 'Permitir nesta rede' } 'a janela pedir permissão para a rede'
    Save-Screen 'pedido'
    Assert ((Get-Reach) -eq '127.0.0.1' -and @(Get-Rules).Count -eq 0) 'sem permissão, o servidor atende só este PC'

    Invoke-InWindow 'Permitir nesta rede'
    Wait-Reach '0.0.0.0' 'o servidor abrir para a rede'
    Assert ((Get-NetConnectionProfile | Select-Object -First 1).NetworkCategory -eq 'Public') 'um clique libera, e a rede continua pública'

    $rule = @(Get-Rules)
    Assert ($rule.Count -eq 1) 'existe uma única regra no firewall'
    Assert ("$($rule[0].Direction) $($rule[0].Action)" -eq 'Inbound Allow') "a regra libera a entrada (perfis: $($rule[0].Profile))"
    $port = $rule[0] | Get-NetFirewallPortFilter
    Assert ("$($port.Protocol) $($port.LocalPort)" -eq 'TCP 8443') 'a regra abre só a porta 8443'
    Assert (($rule[0] | Get-NetFirewallAddressFilter).RemoteAddress -eq 'LocalSubnet') 'a regra aceita só a sub-rede local'
    Assert (($rule[0] | Get-NetFirewallApplicationFilter).Program -eq $Exe) 'a regra vale só para este programa'
    $helper = Start-Process $Exe -ArgumentList '--allow-firewall', '8443' -Wait -PassThru
    Assert ($helper.ExitCode -eq 0 -and @(Get-Rules).Count -eq 1) 'liberar de novo substitui a regra, sem duplicar'

    # ---------- uso pelo painel ----------
    Start-Process $Exe -Wait
    Assert (@(Get-Process MeuDeck).Count -eq 1) 'abrir de novo não cria outra cópia'

    Start-FakePlayer 'Spotify'
    Wait-Until { (Read-Log) -match 'Spotify encontrado' } 'o app enxergar o Spotify'
    # Tocando por último, este vira a "sessão atual" do Windows: é a armadilha do teste.
    Start-FakePlayer 'Navegador'
    Wait-Until { (Read-Log) -match 'Navegador\.exe' } 'o app enxergar o outro player'

    $saved = Get-Content "$data/security.json" -Raw | ConvertFrom-Json
    $pin = [Text.Encoding]::ASCII.GetString([Security.Cryptography.ProtectedData]::Unprotect(
        [Convert]::FromBase64String($saved.protectedPin), $null, 'CurrentUser'))
    Assert ($pin -match '^\d{6}$') 'o PIN está criptografado com a conta do Windows'

    $address = (Get-NetIPAddress -InterfaceIndex $connection.InterfaceIndex -AddressFamily IPv4 | Select-Object -First 1).IPAddress
    $env:MEUDECK_BROWSER = 'msedge'
    node "$PSScriptRoot/../panel/smoke.cjs" $pin "https://${address}:8443"
    Assert ($LASTEXITCODE -eq 0) 'um navegador pareia, conecta e usa os botões pelo endereço da rede'
    Save-Screen 'pronto'

    $commands = @(Get-Content "$Output/Spotify.txt") -join ' '
    Assert ($commands -eq 'Next Pause Play Previous') "o Spotify recebeu cada comando uma vez ($commands)"
    Assert (-not (Test-Path "$Output/Navegador.txt")) 'o outro player não recebeu nenhum comando'
    Get-Process Spotify | Stop-Process
    Wait-Until { (Read-Log) -match 'Spotify não encontrado' } 'o app perceber que o Spotify fechou'
    Assert $true 'o app percebe quando o Spotify fecha'

    # ---------- outra versão, em outra pasta ----------
    $old = (Get-Process MeuDeck).Id
    Start-Process $OtherVersion
    Wait-Until { $running = @(Get-Process MeuDeck); $running.Count -eq 1 -and $running[0].Id -ne $old } 'a outra versão assumir'
    Wait-Reach '127.0.0.1' 'a outra versão ligar o servidor na mesma porta'
    Assert $true 'abrir outra versão fecha a antiga e mantém a porta'
    Invoke-InWindow 'Liberar no firewall'
    Wait-Reach '0.0.0.0' 'o servidor abrir para a rede'
    Assert ((Get-Rules | Get-NetFirewallApplicationFilter).Program -eq $OtherVersion) 'a rede já permitida não é perguntada de novo, só o firewall'

    # ---------- retirada da permissão ----------
    Invoke-InWindow "Remover $($connection.Name)"
    Wait-Reach '127.0.0.1' 'o servidor fechar para a rede'
    Assert $true 'remover a rede fecha o servidor na hora'

    Assert (-not (Test-Path "$data/logs/falhas.txt")) 'nenhuma falha registrada pelo app'
}
finally {
    Save-Screen 'fim'
    Get-Process MeuDeck, Spotify, Navegador -ErrorAction Ignore | Stop-Process
    Copy-Item "$data/logs" $Output -Recurse -ErrorAction Ignore
    Get-Rules | Remove-NetFirewallRule
}
