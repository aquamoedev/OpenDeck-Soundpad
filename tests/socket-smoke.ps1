# PowerShell 7. The test only requests the catalog; it sends no playback command.
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot '..\dist\SoundpadDeck.exe'
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
$deadline = [Threading.CancellationTokenSource]::new(15000)
$token = $deadline.Token
$proc = $null
$socket = $null
$client = $null
function Receive-Frame {
    $block = [ArraySegment[byte]]::new([byte[]]::new(8192))
    $bytes = [IO.MemoryStream]::new()
    try {
        do {
            $part = $socket.ReceiveAsync($block,$token).GetAwaiter().GetResult()
            if ($part.MessageType -ne 'Text') { throw 'Expected a text frame' }
            $bytes.Write($block.Array,0,$part.Count)
        } until ($part.EndOfMessage)
        [Text.Encoding]::UTF8.GetString($bytes.ToArray()) | ConvertFrom-Json
    } finally { $bytes.Dispose() }
}
try {
    $uuid = 'com.local.soundpad.sdPlugin'
    $port = $listener.LocalEndpoint.Port
    $launch = [Diagnostics.ProcessStartInfo]::new($exe, "-port $port -pluginUUID $uuid -registerEvent registerPlugin -info {}")
    $launch.UseShellExecute = $false
    $proc = [Diagnostics.Process]::Start($launch)
    $client = $listener.AcceptTcpClientAsync($token).AsTask().GetAwaiter().GetResult()
    $stream = $client.GetStream()
    $stream.ReadTimeout = 5000
    $reader = [IO.StreamReader]::new($stream,[Text.Encoding]::ASCII,$false,1024,$true)
    $key = ''
    while ($line = $reader.ReadLine()) { if ($line -match '^Sec-WebSocket-Key:\s*(.+)$') { $key = $Matches[1].Trim() } }
    if (!$key) { throw 'Missing WebSocket key' }
    $digest = [Security.Cryptography.SHA1]::HashData([Text.Encoding]::ASCII.GetBytes($key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11'))
    $accept = [Convert]::ToBase64String($digest)
    $response = "HTTP/1.1 101 Switching Protocols`r`nUpgrade: websocket`r`nConnection: Upgrade`r`nSec-WebSocket-Accept: $accept`r`n`r`n"
    $stream.Write([Text.Encoding]::ASCII.GetBytes($response))
    $options = [Net.WebSockets.WebSocketCreationOptions]::new()
    $options.IsServer = $true
    $socket = [Net.WebSockets.WebSocket]::CreateFromStream($stream,$options)
    $registration = Receive-Frame
    if ($registration.event -ne 'registerPlugin' -or $registration.uuid -ne $uuid) { throw 'Invalid registration' }
    $context = 'mock.Default.Keypad.0.0'
    $message = @{ event='sendToPlugin'; context=$context; action='com.local.soundpad.play'; payload=@{request='catalog'} } | ConvertTo-Json -Compress
    $socket.SendAsync([ArraySegment[byte]]::new([Text.Encoding]::UTF8.GetBytes($message)),[Net.WebSockets.WebSocketMessageType]::Text,$true,$token).GetAwaiter().GetResult() | Out-Null
    $reply = Receive-Frame
    if ($reply.event -ne 'sendToPropertyInspector' -or $reply.context -ne $context -or $null -eq $reply.payload.categories) { throw 'Invalid catalog reply' }
    $socket.CloseAsync([Net.WebSockets.WebSocketCloseStatus]::NormalClosure,'done',$token).GetAwaiter().GetResult() | Out-Null
    if (!$proc.WaitForExit(5000)) { throw 'Plugin still running after close' }
    $proc.Refresh()
    if ($proc.ExitCode -ne 0) { throw "Plugin exit code '$($proc.ExitCode)'" }
    Write-Output 'PASS: executable registration, inspector catalog response, close handshake'
} finally {
    if ($socket) { $socket.Dispose() }
    if ($client) { $client.Dispose() }
    $listener.Stop()
    $deadline.Dispose()
    if ($proc) { if (!$proc.HasExited) { $proc.Kill() }; $proc.Dispose() }
}
