& {
$ErrorActionPreference = 'Stop';
$os = Get-CimInstance -ClassName Win32_OperatingSystem;
$cpu = Get-CimInstance -ClassName Win32_Processor;
$drive = [IO.DriveInfo]::new($os.SystemDrive);
$nic = Get-CimInstance -ClassName Win32_PerfFormattedData_Tcpip_NetworkInterface -ErrorAction SilentlyContinue;
$sample = [ordered]@{};
$sample.name = $env:COMPUTERNAME;
$sample.vcpu = ($cpu | Measure-Object -Property NumberOfLogicalProcessors -Sum).Sum;
$sample.cpu_percent = ($cpu | Measure-Object -Property LoadPercentage -Average).Average;
$sample.ram_total_gib = $os.TotalVisibleMemorySize / 1MB;
$sample.ram_used_gib = ($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / 1MB;
$sample.disk_total_gib = $drive.TotalSize / 1GB;
$sample.disk_used_gib = ($drive.TotalSize - $drive.TotalFreeSpace) / 1GB;
$sample.uptime_days = ([datetime]::Now - $os.LastBootUpTime).TotalDays;
if ($nic) { $sample.rx_bytes_per_second = ($nic | Measure-Object -Property BytesReceivedPersec -Sum).Sum; $sample.tx_bytes_per_second = ($nic | Measure-Object -Property BytesSentPersec -Sum).Sum };
$sample.services = @{};
foreach ($service in (Get-Service -Name 'W3SVC','MSSQLSERVER','sshd','docker','nginx' -ErrorAction SilentlyContinue)) { $sample.services[$service.Name] = ($service.Status -eq 'Running') };
$sample | ConvertTo-Json -Compress
}
