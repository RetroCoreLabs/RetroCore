# Quick TCP driver for the retrocore-cli MCP server.
# Usage: pwsh drive.ps1 "machine.start sun3"
param([Parameter(Mandatory=$true)][string]$Cmd, [int]$ReadMs=800)
$tcp = New-Object System.Net.Sockets.TcpClient
$tcp.Connect("127.0.0.1", 46000)
$s = $tcp.GetStream()
$args = @{ name = "cli_run"; arguments = @{ command = $Cmd } }
$req = @{ jsonrpc = "2.0"; id = 1; method = "tools/call"; params = $args } | ConvertTo-Json -Depth 6 -Compress
$bytes = [System.Text.Encoding]::UTF8.GetBytes($req + "`n")
$s.Write($bytes, 0, $bytes.Length); $s.Flush()
Start-Sleep -Milliseconds $ReadMs
$sb = New-Object System.Text.StringBuilder
$buf = New-Object byte[] 16384
while ($s.DataAvailable) {
  $n = $s.Read($buf, 0, $buf.Length)
  if ($n -le 0) { break }
  [void]$sb.Append([System.Text.Encoding]::UTF8.GetString($buf, 0, $n))
}
$tcp.Close()
$sb.ToString()
