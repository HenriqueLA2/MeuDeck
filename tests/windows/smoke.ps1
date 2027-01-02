# Usa o MeuDeck.exe publicado em um Windows de verdade, como uma pessoa usaria: permite a rede pela
# janela, pareia um navegador, controla um player de mentira e um OBS de verdade, abre aplicativos do
# Windows e troca de versão.
# Precisa de um terminal de administrador, para o Windows não parar no pedido do firewall.
param(
    [Parameter(Mandatory)] [string] $Exe,
    # O mesmo app com outro número de versão, para testar a atualização.
    [Parameter(Mandatory)] [string] $OtherVersion,
    # Pasta com o MeuDeck.FakePlayer publicado.
    [Parameter(Mandatory)] [string] $Players,
    # O obs64.exe instalado.
    [Parameter(Mandatory)] [string] $Obs,
    [string] $Output = 'smoke'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData

Add-Type -Namespace Win32 -Name User -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
[DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr first, IntPtr second);
'@

if (-not $env:CI) { throw 'Este teste altera o firewall, o OBS e o %AppData%. Rode só em uma máquina descartável, com CI=true.' }

$Exe = (Resolve-Path $Exe).Path
$OtherVersion = (Resolve-Path $OtherVersion).Path
$Output = (New-Item -ItemType Directory -Force $Output).FullName
$ruleName = 'MeuDeck (painel no celular)'
$data = Join-Path $env:APPDATA 'MeuDeck'
$obsPassword = 'senha-de-teste'
$busy = $null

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

# O app grava trocando o arquivo por um novo. Por um instante, não há nenhum dos dois.
function Read-Data($name) {
    foreach ($attempt in 1..20) {
        $text = Get-Content "$data/$name" -Raw -ErrorAction Ignore
        if ($text) { return $text }
        Start-Sleep -Milliseconds 50
    }
}

function Read-Pin {
    $saved = Read-Data 'security.json' | ConvertFrom-Json
    [Text.Encoding]::ASCII.GetString([Security.Cryptography.ProtectedData]::Unprotect(
        [Convert]::FromBase64String($saved.protectedPin), $null, 'CurrentUser'))
}
function Read-Log { Get-ChildItem "$data/logs/meudeck-*.log" -ErrorAction Ignore | Get-Content -Raw }

# De onde o servidor aceita conexões: 127.0.0.1 é só este PC; 0.0.0.0 é a rede.
function Get-Reach {
    @(Get-NetTCPConnection -LocalPort 8443 -State Listen -ErrorAction Ignore | ForEach-Object LocalAddress) -join ','
}

function Wait-Reach($address, $what) { Wait-Until { (Get-Reach) -eq $address } $what }

# Quem chama usa @(): em PowerShell, uma lista vazia deixa de ser lista ao sair da função.
function Get-Rules { Get-NetFirewallRule -DisplayName $ruleName -ErrorAction Ignore }

function New-Condition($property, $value) { [Windows.Automation.PropertyCondition]::new($property, $value) }

# A janela principal ou, dentro dela, uma que ela abriu.
function Find-Window($title) {
    $name = [Windows.Automation.AutomationElement]::NameProperty
    $window = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', (New-Condition $name 'MeuDeck'))
    if ($window -and $title -ne 'MeuDeck') { $window = $window.FindFirst('Children', (New-Condition $name $title)) }
    $window
}

function Find-InWindow($name, $title = 'MeuDeck') {
    $window = Find-Window $title
    if ($window) { $window.FindFirst('Descendants', (New-Condition ([Windows.Automation.AutomationElement]::NameProperty) $name)) }
}

function Invoke-InWindow($name, $title = 'MeuDeck') {
    Wait-Until { Find-InWindow $name $title } "`"$name`" aparecer na janela $title"
    $element = Find-InWindow $name $title
    $target = $element.FindFirst(
        'Subtree', (New-Condition ([Windows.Automation.AutomationElement]::IsInvokePatternAvailableProperty) $true))
    $target.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# A pergunta que o app faz antes de tirar algo que a pessoa montou ou autorizou.
function Confirm-Question($answer) {
    $isAnswer = [Windows.Automation.AndCondition]::new(
        (New-Condition ([Windows.Automation.AutomationElement]::NameProperty) $answer),
        (New-Condition ([Windows.Automation.AutomationElement]::ControlTypeProperty) ([Windows.Automation.ControlType]::Button)),
        (New-Condition ([Windows.Automation.AutomationElement]::IsEnabledProperty) $true)) # a janela por trás fica parada
    Wait-Until { (Find-Window 'MeuDeck').FindFirst('Descendants', $isAnswer) } "a pergunta com o botão `"$answer`" aparecer"
    Save-Screen "pergunta-$answer"
    (Find-Window 'MeuDeck').FindFirst('Descendants', $isAnswer).GetCurrentPattern(
        [Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# As janelas de salvar e de abrir são as do Windows, e só levam a sério um nome digitado no teclado.
function Submit-File($path) {
    $id = [Windows.Automation.AutomationElement]::AutomationIdProperty
    $isField = [Windows.Automation.AndCondition]::new(
        (New-Condition ([Windows.Automation.AutomationElement]::ControlTypeProperty) ([Windows.Automation.ControlType]::Edit)),
        [Windows.Automation.OrCondition]::new((New-Condition $id '1001'), (New-Condition $id '1148')))
    Wait-Until {
        $field = (Find-Window 'MeuDeck').FindFirst('Descendants', $isField)
        $field -and $field.Current.HasKeyboardFocus
    } 'a janela do Windows para escolher o arquivo'
    Start-Sleep 1
    [Windows.Forms.SendKeys]::SendWait("^a$path{ENTER}")
}

function Get-Front { [Win32.User]::GetForegroundWindow() }

# Um clique em outro programa. Enquanto alguém usa o PC, o Windows não deixa qualquer um mudar o foco.
function Use-OtherWindow($window) {
    $place = $window.Current.BoundingRectangle
    [Windows.Forms.Cursor]::Position = [Drawing.Point]::new($place.X + $place.Width / 2, $place.Y + $place.Height / 2)
    Wait-Until {
        Start-Sleep -Milliseconds 600 # mais que um clique duplo, e tempo de a janela anterior terminar de se mexer
        foreach ($button in 2, 4) { [Win32.User]::mouse_event($button, 0, 0, 0, [UIntPtr]::Zero) }
        Start-Sleep -Milliseconds 200
        (Get-Front) -eq $window.Current.NativeWindowHandle
    } 'a outra janela receber o clique'
}

function Save-Screen($name) {
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = [Drawing.Bitmap]::new($screen.Width, $screen.Height)
    [Drawing.Graphics]::FromImage($image).CopyFromScreen($screen.Location, [Drawing.Point]::Empty, $screen.Size)
    $image.Save((Join-Path $Output "$name.png"))
}

# O Windows identifica o player pelo nome do .exe: uma cópia chamada Spotify.exe se passa pelo Spotify.
function Start-FakePlayer($name) {
    if (-not (Test-Path "$Players/$name.exe")) { Copy-Item "$Players/MeuDeck.FakePlayer.exe" "$Players/$name.exe" }
    Start-Process "$Players/$name.exe" -ArgumentList "`"$Output/$name.txt`""
}

# A configuração que o próprio OBS gravaria: quatro cenas, um microfone, uma live para este PC e sem o assistente inicial.
function Initialize-Obs {
    $folder = Join-Path $env:APPDATA 'obs-studio'
    New-Item -ItemType Directory -Force "$folder/basic/scenes", "$folder/basic/profiles/Teste", "$folder/plugin_config/obs-websocket" | Out-Null
    # Com LastVersion (30.0.2), o OBS entende que está sendo atualizado e aproveita este arquivo.
    '[General]', 'FirstRun=true', 'InfoIncrement=1000', 'LastVersion=503316482', '[Basic]', 'Profile=Teste',
        'ProfileDir=Teste', 'SceneCollection=Teste', 'SceneCollectionFile=Teste' | Set-Content "$folder/global.ini"
    $videos = New-Item -ItemType Directory -Force "$env:TEMP/gravacoes"
    '[General]', 'Name=Teste', '[Video]', 'BaseCX=640', 'BaseCY=360', 'OutputCX=640', 'OutputCY=360', 'FPSCommon=10',
        '[SimpleOutput]', "FilePath=$($videos.FullName -replace '\\', '/')", 'VBitrate=300' |
        Set-Content "$folder/basic/profiles/Teste/basic.ini"
    @{ type = 'rtmp_custom'; settings = @{ server = 'rtmp://127.0.0.1:1935/live'; key = 'teste'; use_auth = $false } } |
        ConvertTo-Json | Set-Content "$folder/basic/profiles/Teste/service.json"
    Copy-Item "$PSScriptRoot/obs-scenes.json" "$folder/basic/scenes/Teste.json"
    @{ first_load = $false; server_enabled = $true; server_port = 4455; alerts_enabled = $false; auth_required = $true; server_password = $obsPassword } |
        ConvertTo-Json | Set-Content "$folder/plugin_config/obs-websocket/config.json"
}

function Start-Obs {
    Start-Process $Obs -WorkingDirectory (Split-Path $Obs) -ArgumentList '--multi', '--disable-shutdown-check', '--disable-updater'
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

    # ---------- iniciar com o Windows ----------
    $run = 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Run'
    $choices = 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Explorer/StartupApproved/Run'
    function Get-Startup { Get-ItemProperty $run -Name MeuDeck -ErrorAction Ignore | ForEach-Object MeuDeck }
    function Get-StartupBox {
        (Find-InWindow 'Iniciar com o Windows').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    }
    function Test-Startup { (Get-StartupBox).Current.ToggleState -eq 'On' }

    Assert (-not (Get-Startup) -and -not (Test-Startup)) 'o app não se põe sozinho para iniciar com o Windows'
    (Get-StartupBox).Toggle()
    Wait-Until { Test-Startup } 'a opção de iniciar com o Windows ligar'
    Assert ((Get-Startup) -eq "`"$Exe`" --startup") 'ligar a opção registra este programa, só para esta conta'

    # É o que o Windows anota quando a pessoa desliga o app em Configurações, Aplicativos, Inicialização.
    if (-not (Test-Path $choices)) { New-Item $choices | Out-Null }
    Set-ItemProperty $choices -Name MeuDeck -Type Binary -Value ([byte[]](3, 0, 0, 0, 9, 9, 9, 9, 9, 9, 9, 1))
    Wait-Until { -not (Test-Startup) } 'a janela mostrar o que foi decidido nas Configurações do Windows'
    (Get-StartupBox).Toggle()
    Wait-Until { Test-Startup } 'a opção ligar de novo'
    Assert (-not (Get-ItemProperty $choices -Name MeuDeck -ErrorAction Ignore)) 'o app respeita as Configurações do Windows'

    # O que o Windows faz quando a pessoa entra na conta.
    Get-Process MeuDeck | Stop-Process
    Wait-Until { -not (Get-Process MeuDeck -ErrorAction Ignore) } 'o app fechar'
    Start-Process cmd -ArgumentList "/c start `"`" $(Get-Startup)" -WindowStyle Hidden
    Wait-Reach '0.0.0.0' 'o app iniciar com o Windows e voltar para a rede'
    Start-Sleep 2
    Assert (-not (Find-Window 'MeuDeck')) 'iniciado pelo Windows, o app vai direto para a bandeja'
    Start-Process cmd -ArgumentList "/c start `"`" $(Get-Startup)" -WindowStyle Hidden -Wait
    Start-Sleep 3
    Assert (@(Get-Process MeuDeck).Count -eq 1 -and -not (Find-Window 'MeuDeck')) 'com o app já aberto, o Windows não o traz para a tela'

    # ---------- uso pelo painel ----------
    Start-Process $Exe -Wait
    Wait-Until { Find-Window 'MeuDeck' } 'a janela aparecer'
    Assert (@(Get-Process MeuDeck).Count -eq 1) 'abrir de novo não cria outra cópia, só mostra a janela'

    Start-FakePlayer 'Spotify'
    Wait-Until { (Read-Log) -match 'Modo Spotify: player encontrado' } 'o app enxergar o Spotify'
    # Tocando por último, este vira a "sessão atual" do Windows: é a armadilha do teste.
    Start-FakePlayer 'Navegador'
    Wait-Until { (Read-Log) -match 'Navegador\.exe' } 'o app enxergar o outro player'

    Assert ((Read-Log) -notmatch 'OBS') 'sem o OBS, o app funciona normalmente'
    Initialize-Obs
    Start-Obs
    Wait-Until { (Read-Log) -match 'OBS conectado, com 4 cenas' } 'o app conectar ao OBS' 60
    Assert $true 'o app encontra o OBS e lê a senha na configuração dele'

    $pin = Read-Pin
    Assert ($pin -match '^\d{6}$') 'o PIN está criptografado com a conta do Windows'

    $address = (Get-NetIPAddress -InterfaceIndex $connection.InterfaceIndex -AddressFamily IPv4 | Select-Object -First 1).IPAddress
    $env:MEUDECK_BROWSER = 'msedge'
    node "$PSScriptRoot/../panel/smoke.cjs" $pin "https://${address}:8443" $obsPassword
    Assert ($LASTEXITCODE -eq 0) 'um navegador pareia, conecta e usa os botões pelo endereço da rede'
    Save-Screen 'pronto'
    Start-Process $Exe -Wait # traz a janela para a frente
    Start-Sleep 1
    Save-Screen 'janela' # a foto do guia
    $panel = Read-Data 'panel.json' | ConvertFrom-Json
    $page = $panel.pages[1]
    Assert ("$($page.name): $(@($page.buttons.name) -join ' ')" -eq 'Transmissão: Partida Início') 'o que foi feito no celular fica guardado no PC'
    Assert ($panel.theme -eq 'custom' -and $panel.customTheme.shape -eq 'round' -and (Test-Path "$data/theme-photo")) 'o tema montado e a foto dele também'
    (Get-Process obs64).CloseMainWindow() | Out-Null
    Wait-Until { (Read-Log) -match 'OBS fechado' } 'o app perceber que o OBS fechou'
    Assert ((Read-Data 'panel.json') -match 'Partida') 'o app percebe quando o OBS fecha, e as teclas das cenas ficam'
    Get-Process obs64 -ErrorAction Ignore | Wait-Process -Timeout 30

    # ---------- porta e senha digitadas ----------
    $dialog = 'Configurar OBS'
    Invoke-InWindow $dialog
    Invoke-InWindow 'Digitar a porta e a senha' $dialog
    $password = (Find-Window $dialog).FindFirst(
        'Descendants', (New-Condition ([Windows.Automation.AutomationElement]::IsPasswordProperty) $true))
    $password.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('senha-errada')
    Save-Screen 'configurar-obs'
    Invoke-InWindow 'Salvar' $dialog
    Wait-Until { -not (Find-InWindow 'Salvar' $dialog) } 'a janela de configuração do OBS fechar'
    Start-Obs
    Wait-Until { (Read-Log) -match 'OBS recusou a senha' } 'o app usar a senha digitada' 60
    Assert (Find-InWindow 'O OBS recusou a senha. Confira em "Configurar OBS".') 'a senha errada é explicada na janela'
    $secrets = Read-Data 'security.json'
    Assert ($secrets -match 'protectedPassword' -and $secrets -notmatch 'senha-errada') 'a senha digitada fica criptografada'
    Get-Process obs64 | Stop-Process

    # ---------- aplicativos ----------
    $picker = 'Escolher aplicativos'
    function Set-Apps($names, [switch] $Removing) {
        Invoke-InWindow $picker
        Wait-Until { ($save = Find-InWindow 'Salvar' $picker) -and $save.Current.IsEnabled } 'a lista de aplicativos aparecer'
        foreach ($name in $names) {
            $box = (Find-InWindow 'Aplicativos' $picker).FindFirst(
                'Children', (New-Condition ([Windows.Automation.AutomationElement]::NameProperty) $name))
            $box.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
        }
        Save-Screen "aplicativos-$($names.Count)"
        Invoke-InWindow 'Salvar' $picker
        if ($Removing) { Confirm-Question 'Tirar' }
        Wait-Until { -not (Find-Window $picker) } 'a janela de aplicativos fechar'
    }
    # O papel do celular, sem navegador.
    function Push-Key($name) {
        $answer = node "$PSScriptRoot/../panel/press.cjs" "https://${address}:8443" $pin "$env:TEMP/chave.txt" $name
        if ($LASTEXITCODE -ne 0) { throw "FALHOU: a tecla $name não respondeu" }
        $answer = $answer | ConvertFrom-Json
        Write-Host "    $name respondeu em $($answer.ms) ms"
        $answer
    }

    Set-Apps 'Notepad', 'Calculator'
    $buttons = Read-Data 'panel.json'
    Assert ($buttons -match 'Notepad' -and $buttons -notmatch 'notepad\.exe') 'cada aplicativo marcado vira uma tecla, sem o caminho dele'

    Start-Process charmap
    $byHandle = { param($process) [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle) }
    Wait-Until { (Get-Process charmap).MainWindowHandle -ne 0 } 'a outra janela abrir'
    $other = & $byHandle (Get-Process charmap)
    [Win32.User]::SetWindowPos($other.Current.NativeWindowHandle, -1, 0, 0, 0, 0, 1) | Out-Null # sempre visível, para o clique não errar

    Use-OtherWindow $other
    Assert (Push-Key 'Notepad').ok 'tocar na tecla abre o aplicativo'
    Wait-Until { ($process = Get-Process notepad -ErrorAction Ignore) -and (Get-Front) -eq $process.MainWindowHandle } 'o aplicativo aparecer na frente'
    $notepad = Get-Front
    Use-OtherWindow $other
    Assert ((Push-Key 'Notepad').ok -and (Get-Front) -eq $notepad) 'tocar de novo traz a mesma janela para a frente'
    [Windows.Automation.AutomationElement]::FromHandle($notepad).GetCurrentPattern(
        [Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Minimized')
    Use-OtherWindow $other
    Assert ((Push-Key 'Notepad').ok -and (Get-Front) -eq $notepad) 'uma janela minimizada também volta'
    Assert (@(Get-Process notepad).Count -eq 1) 'o aplicativo não é aberto duas vezes'
    Get-Process notepad, charmap | Stop-Process

    $before = Read-Data 'panel.json'
    Set-Apps @('Notepad') -Removing
    Assert ((Read-Data 'panel.json') -notmatch 'Notepad') 'desmarcar o aplicativo retira a tecla, depois de perguntar'
    Set-Apps @('Notepad')
    $names = { param($json) @(($json | ConvertFrom-Json).pages.buttons | ForEach-Object { "$($_.id) $($_.name)" }) -join ', ' }
    Assert ((& $names (Read-Data 'panel.json')) -eq (& $names $before)) 'marcar de novo devolve a tecla ao mesmo lugar'

    # ---------- cópias de segurança ----------
    function Restart-App {
        Get-Process MeuDeck | Stop-Process
        Wait-Until { -not (Get-Process MeuDeck -ErrorAction Ignore) } 'o app fechar'
        Start-Process $Exe
        Wait-Until { Find-Window 'MeuDeck' } 'a janela aparecer'
    }
    Get-ChildItem "$data/copies" -ErrorAction Ignore | Remove-Item # as que as mudanças de antes já geraram
    Restart-App # o app só guarda uma por leva de mudanças; reaberto, começa outra
    $before = Read-Data 'panel.json'
    Set-Apps @('Notepad') -Removing
    Assert (@(Get-ChildItem "$data/copies").Count -eq 1) 'o painel de antes de tirar um aplicativo fica guardado'
    Restart-App # agora ninguém mais lembra das teclas retiradas, só a cópia
    Move-Item "$data/theme-photo" "$env:TEMP/theme-photo"
    $copies = 'Cópias de segurança'
    Invoke-InWindow $copies
    Wait-Until { Find-InWindow 'Cópias guardadas' $copies } 'a janela de cópias abrir'
    $item = New-Condition ([Windows.Automation.AutomationElement]::IsSelectionItemPatternAvailableProperty) $true
    Wait-Until { (Find-InWindow 'Cópias guardadas' $copies).FindFirst('Descendants', $item) } 'a cópia aparecer na lista'
    (Find-InWindow 'Cópias guardadas' $copies).FindFirst('Descendants', $item).GetCurrentPattern(
        [Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Save-Screen 'copias'
    Invoke-InWindow 'Restaurar' $copies
    Confirm-Question 'Restaurar'
    Wait-Until { (& $names (Read-Data 'panel.json')) -eq (& $names $before) } 'o painel voltar a ser o da cópia'
    Assert ((Read-Data 'apps.json') -match 'Notepad') 'restaurar uma cópia devolve as teclas e o aplicativo'
    Assert ((Get-FileHash "$data/theme-photo").Hash -eq (Get-FileHash "$env:TEMP/theme-photo").Hash) 'e a foto do tema'

    $file = Join-Path $Output 'painel.meudeck'
    Invoke-InWindow 'Salvar em um arquivo' $copies
    Submit-File $file
    Wait-Until { (Get-Content $file -Raw -ErrorAction Ignore) -match 'Notepad' } 'o arquivo ser salvo'
    # O mesmo arquivo, como se viesse de outro PC: o Bloco de Notas ficava em outra pasta, e havia mais dois programas.
    $copy = Get-Content $file -Raw | ConvertFrom-Json
    ($copy.apps | Where-Object name -eq 'Notepad').target = 'C:\Outro PC\notepad.exe'
    $copy.apps += 'Script|C:\Windows\System32\cmd.exe', 'Jogo|X:\jogo.exe' | ForEach-Object {
        $name, $target = $_ -split '\|'
        [pscustomobject] @{ id = [guid]::NewGuid().ToString('N'); name = $name; target = $target }
    }
    $copy | ConvertTo-Json -Depth 20 | Set-Content $file
    Invoke-InWindow 'Abrir um arquivo' $copies
    Submit-File $file
    $all = [Windows.Automation.Condition]::TrueCondition
    Wait-Until {
        $text = @((Find-Window 'MeuDeck').FindAll('Descendants', $all) | ForEach-Object { $_.Current.Name }) -join ' '
        $text -match 'System32\\cmd\.exe' -and $text -match 'Não encontrei neste PC: Jogo'
    } 'a pergunta mostrar o programa desconhecido e o que falta'
    Confirm-Question 'Restaurar'
    Wait-Until { (Read-Data 'apps.json') -match 'cmd\.exe' } 'o painel do arquivo entrar no lugar'
    $apps = (Read-Data 'apps.json' | ConvertFrom-Json).apps
    Assert (($apps | Where-Object name -eq 'Notepad').target -like 'shell:AppsFolder\*') 'um arquivo de outro PC encontra aqui o aplicativo, pelo nome'
    Assert ($apps.name -notcontains 'Jogo') 'o que não existe neste PC fica fora da lista'
    Invoke-InWindow 'Fechar' $copies

    $commands = @(Get-Content "$Output/Spotify.txt") -join ' '
    Assert ($commands -eq 'Next Pause Play Previous') "o Spotify recebeu cada comando uma vez ($commands)"
    Assert (-not (Test-Path "$Output/Navegador.txt")) 'o outro player não recebeu nenhum comando'
    Get-Process Navegador | Stop-Process

    # ---------- modo YouTube e abrir o Spotify ----------
    function Use-Media($step) {
        node "$PSScriptRoot/../panel/media.cjs" "https://${address}:8443" $pin "$env:TEMP/chave.txt" $step
        Assert ($LASTEXITCODE -eq 0) "as teclas de mídia funcionam ($step)"
    }
    # No Menu Iniciar, como fica depois de instalado. O Windows leva alguns segundos para mostrar um atalho novo.
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut("$env:APPDATA/Microsoft/Windows/Start Menu/Programs/Spotify.lnk")
    $shortcut.TargetPath = (Resolve-Path "$Players/Spotify.exe").Path
    $shortcut.Save()
    "$Output/Spotify.txt", '--calado' | Set-Content "$Players/Spotify.args"
    $edge = "${env:ProgramFiles(x86)}/Microsoft/Edge/Application/msedge.exe"
    Start-Process $edge -ArgumentList "--user-data-dir=`"$env:TEMP/perfil-video`"", '--no-first-run', '--no-default-browser-check',
        '--autoplay-policy=no-user-gesture-required', "`"file:///$($PSScriptRoot -replace '\\', '/')/video.html`""
    Wait-Until { (Read-Log) -match 'apps com mídia: .*MSEdge' } 'o vídeo começar no Edge' 60
    Use-Media 'video'
    Save-Screen 'video'
    $now = @(Get-Content "$Output/Spotify.txt") -join ' '
    Assert ($now -eq $commands) 'no modo YouTube, o Spotify não recebeu nada'
    Get-CimInstance Win32_Process -Filter "Name = 'msedge.exe'" | Where-Object CommandLine -match 'perfil-video' |
        ForEach-Object { Stop-Process $_.ProcessId -ErrorAction Ignore }

    Get-Process Spotify | Stop-Process
    Wait-Until { (Read-Log) -match 'Modo Spotify: player não encontrado' } 'o app perceber que o Spotify fechou'
    Assert $true 'o app percebe quando o Spotify fecha'
    $installed = (New-Object -ComObject Shell.Application).NameSpace('shell:AppsFolder')
    Wait-Until { $installed.Items() | Where-Object Name -eq 'Spotify' } 'o Windows pôr o Spotify no Menu Iniciar' 60
    Remove-Item "$Output/Spotify.txt"
    Use-Media 'abrir'
    Assert (@(Get-Content "$Output/Spotify.txt")[0] -eq 'Teclado') 'o primeiro play vai direto para a janela do Spotify'
    Save-Screen 'spotify-aberto'
    Get-Process Spotify | Stop-Process

    # ---------- outra versão, em outra pasta ----------
    $old = (Get-Process MeuDeck).Id
    Start-Process $OtherVersion
    Wait-Until { $running = @(Get-Process MeuDeck); $running.Count -eq 1 -and $running[0].Id -ne $old } 'a outra versão assumir'
    Wait-Reach '127.0.0.1' 'a outra versão ligar o servidor na mesma porta'
    Assert $true 'abrir outra versão fecha a antiga e mantém a porta'
    Assert ((Get-Startup) -eq "`"$OtherVersion`" --startup") 'a versão aberta por último é a que inicia com o Windows'
    (Get-StartupBox).Toggle()
    Wait-Until { -not (Test-Startup) } 'a opção de iniciar com o Windows desligar'
    Assert (-not (Get-Startup)) 'desligar a opção não deixa nada para trás'
    Invoke-InWindow 'Liberar no firewall'
    Wait-Reach '0.0.0.0' 'o servidor abrir para a rede'
    Assert ((Get-Rules | Get-NetFirewallApplicationFilter).Program -eq $OtherVersion) 'a rede já permitida não é perguntada de novo, só o firewall'

    # ---------- versão nova ----------
    # A pergunta vai para o GitHub de verdade. Esta cópia diz ser a 0.0.1, então qualquer versão publicada é mais nova.
    Wait-Until { (Read-Data 'updates.json') -match '"latest"' } 'o app perguntar se há versão nova' 100
    $latest = (Read-Data 'updates.json' | ConvertFrom-Json).latest
    Assert ([version] $latest -ge [version] '1.0.0') "o GitHub diz qual é a última versão ($latest)"
    Assert (Find-InWindow "Baixar a versão $latest") "a janela oferece a versão $latest"
    Save-Screen 'versao-nova'
    Invoke-InWindow "Baixar a versão $latest"
    Wait-Until { Get-CimInstance Win32_Process | Where-Object CommandLine -match "MeuDeck/releases/tag/v$latest" } 'o navegador abrir a página da versão'
    Assert $true 'o link abre a página dela no navegador'
    $box = (Find-InWindow 'Avisar quando sair versão nova').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    $box.Toggle()
    Wait-Until { (Read-Data 'updates.json') -match '"enabled": false' } 'a opção desligar'
    Assert (-not (Find-InWindow "Baixar a versão $latest")) 'desligada a opção, o app não fala mais de versões'
    $box.Toggle()

    # O .NET extrai nesta pasta o que não consegue rodar de dentro do .exe. Antivírus desconfiam disso.
    Assert (-not (Test-Path "$env:TEMP/.net/MeuDeck")) 'o programa roda sem extrair nada para a pasta temporária'

    # ---------- retirada da permissão ----------
    Invoke-InWindow 'Remover Celular do teste'
    Confirm-Question 'Remover'
    Wait-Until { (Read-Pin) -ne $pin } 'o PIN mudar'
    Assert ((Read-Data 'security.json') -notmatch 'Celular do teste') 'remover um celular também troca o PIN, que ficou no histórico dele'
    Invoke-InWindow "Remover $($connection.Name)"
    Confirm-Question 'Remover'
    Wait-Reach '127.0.0.1' 'o servidor fechar para a rede'
    Assert $true 'remover a rede fecha o servidor na hora'

    # ---------- desligar o PC ----------
    # As duas mensagens que o Windows manda a cada programa. Aqui, ninguém o mata em seguida: ele sai sozinho.
    $window = [IntPtr](Find-Window 'MeuDeck').Current.NativeWindowHandle
    $canEnd = [Win32.User]::SendMessage($window, 0x11, 0, 0)
    [Win32.User]::SendMessage($window, 0x16, 1, 0) | Out-Null
    Wait-Until { -not (Get-Process MeuDeck -ErrorAction Ignore) } "o app fechar com o Windows (janela $window, resposta $canEnd)" 10
    Assert ($canEnd -eq 1 -and (Read-Log).TrimEnd() -match 'Servidor desligado\.$') 'ao desligar o PC, o app se despede dos celulares antes de sair'

    # ---------- rede que a pessoa ainda não permitiu, com o app abrindo sozinho ----------
    Start-Process $Exe -ArgumentList '--startup'
    Wait-Until { (Read-Data 'security.json' | ConvertFrom-Json).PSObject.Properties['askedNetworks'] } 'o app avisar sobre a rede'
    $sent = {
        $file = Get-Item "$env:LOCALAPPDATA/Microsoft/Windows/Notifications/wpndatabase.db*" | ForEach-Object {
            $stream = [IO.File]::Open($_.FullName, 'Open', 'Read', 'ReadWrite,Delete')
            $copy = [IO.MemoryStream]::new(); $stream.CopyTo($copy); $stream.Dispose()
            [Text.Encoding]::UTF8.GetString($copy.ToArray()) + [Text.Encoding]::Unicode.GetString($copy.ToArray())
        }
        ($file -join '').Contains('parado nesta rede')
    }
    Wait-Until $sent 'o aviso chegar ao Windows'
    Assert (-not (Find-Window 'MeuDeck')) 'com a janela fechada, o Windows avisa que falta permitir a rede'
    Get-Process MeuDeck | Stop-Process
    Wait-Until { -not (Get-Process MeuDeck -ErrorAction Ignore) } 'o app fechar'

    # ---------- arquivos em uso ou de outra versão ----------
    $panel = Read-Data 'panel.json'
    $busy = [IO.File]::Open("$data/panel.json", 'Open', 'ReadWrite', 'None') # como um antivírus lendo tudo ao ligar o PC
    Start-Process $Exe
    Start-Sleep 2
    $busy.Dispose()
    Wait-Until { Find-Window 'MeuDeck' } 'o app abrir depois que o arquivo foi liberado'
    Assert ((Read-Data 'panel.json') -eq $panel) 'um arquivo em uso ao abrir não custa nada do painel'
    Get-Process MeuDeck | Stop-Process
    Wait-Until { -not (Get-Process MeuDeck -ErrorAction Ignore) } 'o app fechar'

    $newer = '{ "version": 99, "pages": [] }'
    Set-Content "$data/panel.json" $newer -NoNewline
    $startup = Get-Startup
    Start-Process $Exe
    Wait-Until { Find-Window 'MeuDeck' } 'o app explicar que o painel é de uma versão mais nova'
    Start-Sleep 1
    Save-Screen 'versao-mais-nova'
    (Get-Process MeuDeck).CloseMainWindow() | Out-Null
    Wait-Until { -not (Get-Process MeuDeck -ErrorAction Ignore) } 'o app sair'
    Assert ((Read-Data 'panel.json') -eq $newer -and (Get-Startup) -eq $startup) 'uma versão antiga não toca no painel de uma mais nova'

    Assert (-not (Test-Path "$data/logs/falhas.txt")) 'nenhuma falha registrada pelo app'
}
finally {
    Save-Screen 'fim'
    if ($busy) { $busy.Dispose() }
    Get-Process MeuDeck, Spotify, Navegador, obs64, notepad, charmap -ErrorAction Ignore | Stop-Process
    Copy-Item "$data/logs" $Output -Recurse -ErrorAction Ignore
    Get-Rules | Remove-NetFirewallRule
}
