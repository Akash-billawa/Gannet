# Bounded V-73.1 environment probe (no fixture seeding, no production writes).
$targets = @(
  @{Host='router.bittorrent.com';Port=6881;Proto='UDP'},
  @{Host='tracker.opentrackr.org';Port=1337;Proto='TCP'}
)
foreach($t in $targets){
  try {
    $ips = [System.Net.Dns]::GetHostAddresses($t.Host) | Select-Object -First 2
    "DNS $($t.Host) -> $($ips -join ',')"
  } catch { "DNS $($t.Host) FAILED: $($_.Exception.Message)" }
  try {
    if($t.Proto -eq 'TCP'){
      $c = New-Object System.Net.Sockets.TcpClient
      $iar = $c.BeginConnect($t.Host,$t.Port,$null,$null)
      $ok = $iar.AsyncWaitHandle.WaitOne(3000)
      "TCP $($t.Host):$($t.Port) reachable=$ok"
      $c.Close()
    } else {
      $udp = New-Object System.Net.Sockets.UdpClient
      $udp.Client.ReceiveTimeout = 2000
      $bytes = [byte[]](0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01)
      $udp.Send($bytes,$bytes.Length,$t.Host,$t.Port) | Out-Null
      $remote = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any,0)
      try { $reply = $udp.Receive([ref]$remote); "UDP $($t.Host):$($t.Port) reply_bytes=$($reply.Length)" }
      catch { "UDP $($t.Host):$($t.Port) no_reply_in_2s (environment-bound)" }
      $udp.Close()
    }
  } catch { "$($t.Proto) $($t.Host):$($t.Port) FAILED: $($_.Exception.Message)" }
}
