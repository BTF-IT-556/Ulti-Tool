# Embedded in the executable. Only the explicitly reviewed action is dispatched.
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
Import-Module "$PSHOME\Modules\Storage\Storage.psd1" -ErrorAction Stop
$d = Get-Disk -Number $number -ErrorAction Stop
if ($null -eq $d -or $d.UniqueId.Trim() -cne $uid -or $d.Path.Trim() -ine $path -or
    $d.Size -ne $bytes -or $d.PartitionStyle.ToString() -ne $style -or $d.NumberOfPartitions -ne $parts -or
    $d.IsBoot -ne $false -or $d.IsSystem -ne $false -or $d.IsOffline -ne $false -or
    $d.IsReadOnly -ne $false -or $d.IsClustered -or $d.BootFromDisk) { throw 'Disk identity or protection changed.' }
if ($part -gt 0) {
    $p = Get-Partition -DiskNumber $number -PartitionNumber $part
    if ($null -eq $p -or $p.IsBoot -or $p.IsSystem -or $p.IsReadOnly -or $p.IsShadowCopy -or $p.IsOffline -or
        $p.Offset -ne $offset -or $p.Size -ne $length -or $p.IsHidden -or
        (([string]$p.DriveLetter).Trim([char]0) -ine $letter) -or ($volume -and $volume -notin $p.AccessPaths)) { throw 'Partition identity or protection changed.' }
    if ($p.GptType -and ([string]$p.GptType).Trim('{}') -ine 'ebd0a0a2-b9e5-4433-87c0-68b6b72699c7') { throw 'Protected partition.' }
}
switch ($action) {
    'Initialize' {
        if ($d.PartitionStyle -ne 'RAW' -or $parts -ne 0) { throw 'Disk is not empty.' }
        Initialize-Disk -InputObject $d -PartitionStyle $value -Confirm:$false
    }
    'Create' {
        if ($amount -gt $d.LargestFreeExtent) { throw 'Free extent is too small.' }
        New-Partition -InputObject $d -Size $amount -AssignDriveLetter -Alignment 1048576 -Confirm:$false | Out-Null
    }
    'Clear' {
        if ($parts -gt 0) {
            $all = @(Get-Partition -DiskNumber $number)
            if ($all.Count -ne $parts -or @($all | Where-Object { $_.IsSystem -or $_.IsBoot -or $_.IsActive -or $_.IsReadOnly -or $_.IsHidden -or $_.IsOffline }).Count) { throw 'Contains a protected partition.' }
        }
        Clear-Disk -InputObject $d -RemoveData -Confirm:$false
    }
    'Delete' { Remove-Partition -InputObject $p -Confirm:$false }
    'Label' {
        $v = @(Get-Volume -Partition $p)
        if ($v.Count -ne 1 -or ($volume -and $v[0].Path -ine $volume)) { throw 'Cannot identify the volume.' }
        Set-Volume -InputObject $v[0] -NewFileSystemLabel $value
    }
    'Letter' {
        if (Get-PSDrive -Name $value -ErrorAction SilentlyContinue) { throw 'Drive letter in use.' }
        Set-Partition -InputObject $p -NewDriveLetter $value -Confirm:$false
    }
    'Unmount' {
        Remove-PartitionAccessPath -InputObject $p -AccessPath ($letter + ':\') -Confirm:$false
    }
    'Active' { Set-Partition -InputObject $p -IsActive ($value -eq 'Active') -Confirm:$false }
    'Format' {
        $opts = @{}
        if ($cluster -gt 0) { $opts.AllocationUnitSize = $cluster }
        if ($full) { $opts.Full = $true }
        Format-Volume -Partition $p -FileSystem $value @opts -Confirm:$false | Out-Null
    }
    { $_ -in 'Resize','Split','Extend' } {
        $limits = Get-PartitionSupportedSize -DiskNumber $number -PartitionNumber $part
        if ($action -eq 'Extend') { $amount = $limits.SizeMax }
        if ($amount -lt $limits.SizeMin -or $amount -gt $limits.SizeMax) {
            throw "Size outside supported range $($limits.SizeMin) to $($limits.SizeMax) bytes."
        }
        if ($action -eq 'Split' -and (($amount -ge $length) -or (($length-$amount) -lt 16MB))) { throw 'Leave at least 16 MiB for the new partition.' }
        Resize-Partition -InputObject $p -Size $amount -Confirm:$false
        if ($action -eq 'Split') {
            $new = Get-Disk -Number $number
            if ($new.Path -ine $path -or $new.UniqueId.Trim() -cne $uid -or $new.IsBoot -or $new.IsSystem -or
                (Get-Partition -DiskNumber $number -PartitionNumber $part).Size -ne $amount) { throw 'Stopped after resize. Verify the partition map.' }
            New-Partition -InputObject $new -Offset ($offset+$amount) -Size ($length-$amount) -AssignDriveLetter -Confirm:$false | Out-Null
        }
    }
    default { throw 'Unsupported operation.' }
}
'Operation completed. Refresh the partition map before making another change.'
