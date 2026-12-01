# Test launcher helper only. Dot-source to load; no server is started by importing.
function Get-AcceptanceTcpRows([string[]]$Lines, [int]$Port) {
    if ($Port -ne 33386) { throw 'PROTECTED_PORT' }
    foreach ($line in $Lines) {
        $fields = @($line.Trim() -split '\s+')
        if ($fields.Count -ne 5 -or $fields[0] -ne 'TCP' -or
            $fields[1] -notmatch (':' + $Port + '$') -or $fields[3] -ne 'LISTENING') { continue }
        $owner = 0
        if (-not [int]::TryParse($fields[4], [ref]$owner) -or $owner -le 0) {
            throw 'LISTENER INVALID_PID'
        }
        [pscustomobject]@{ Endpoint = $fields[1]; Owner = $owner }
    }
}

function Assert-AcceptanceListener([string[]]$Lines, [int]$ExpectedProcessId, [int]$Port = 33386) {
    $rows = @(Get-AcceptanceTcpRows $Lines $Port)
    if ($rows.Count -eq 0) { throw 'LISTENER ABSENT' }
    if ($rows.Count -ne 1) { throw 'LISTENER MULTIPLE' }
    if ($rows[0].Endpoint -cne "127.0.0.1:${Port}") { throw 'LISTENER ADDRESS_MISMATCH' }
    if ($rows[0].Owner -ne $ExpectedProcessId) { throw 'LISTENER PID_MISMATCH' }
}

function Start-AcceptanceMySql([string]$Root) {
    $port = 33386
    $exe = 'C:\Program Files\MySQL\MySQL Server 8.0\bin\mysqld.exe'
    Assert-V2Executable $exe
    $directory = Get-Item -LiteralPath $Root -ErrorAction Stop
    $expectedPrefix = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\earlycare-three-way-v2-'
    if (-not $directory.PSIsContainer -or
        -not $directory.FullName.StartsWith($expectedPrefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'DATADIR NOT_OWNED' }
    $data = Get-Item -LiteralPath (Join-Path $directory.FullName 'data') -ErrorAction Stop
    for ($part = $data; $part; $part = $part.Parent) {
        if ($part.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'DATADIR REPARSE_POINT' }
    }
    if ($directory.Parent.FullName -ine [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') -or
        $directory.Name -cnotmatch '^earlycare-three-way-v2-[a-f0-9]{32}$') { throw 'DATADIR NOT_OWNED' }
    $auto = Get-Item -LiteralPath (Join-Path $data.FullName 'auto.cnf') -ErrorAction Stop
    if ($auto.PSIsContainer -or ($auto.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $auto.LastWriteTimeUtc -lt $directory.CreationTimeUtc -or
        [DateTime]::UtcNow - $directory.CreationTimeUtc -gt [TimeSpan]::FromMinutes(10)) { throw 'DATADIR NOT_FRESH' }
    $pidFile = Join-Path $data.FullName 'acceptance-instance.pid'
    if (Test-Path -LiteralPath $pidFile) { throw 'DATADIR PID_FILE_EXISTS' }
    $uuidLine = @(Get-Content -LiteralPath (Join-Path $data.FullName 'auto.cnf') -ErrorAction Stop |
        Where-Object { $_ -match '^server-uuid=[0-9a-f-]{36}$' })
    if ($uuidLine.Count -ne 1) { throw 'DATADIR UUID_INVALID' }
    $uuid = $uuidLine[0].Substring(12)
    if ($uuid -eq 'b2df38cb-e808-11f1-83eb-002b6705ca96') { throw 'DATADIR PROTECTED_UUID' }
    $lines = @(netstat.exe -ano -p tcp)
    if ($LASTEXITCODE -ne 0) { throw 'LISTENER_NETSTAT_FAILED' }
    if (@(Get-AcceptanceTcpRows $lines $port).Count) { throw 'LISTENER PORT_OCCUPIED' }
    $config = [Diagnostics.ProcessStartInfo]::new()
    $config.FileName = $exe
    $config.UseShellExecute = $false
    $config.CreateNoWindow = $true
    $config.Arguments = '--no-defaults --basedir="{0}" --datadir="{1}" --bind-address=127.0.0.1 --port=33386 --mysqlx=OFF --named-pipe=OFF --shared-memory=OFF --skip-log-bin --skip-general-log --skip-slow-query-log --console --pid-file="{2}"' -f (Split-Path (Split-Path $exe -Parent) -Parent), $data.FullName, $pidFile
    $launchUtc = [DateTime]::UtcNow
    $process = [Diagnostics.Process]::Start($config)
    [pscustomobject]@{
        Process = $process; Executable = $exe; DataDir = $data.FullName; Uuid = $uuid; Port = $port
        PidFile = $pidFile; LaunchUtc = $launchUtc; PortWasFree = $true; Listener = $null
        LaunchStartedUtc = $null; ListenerStartedUtc = $null; ObservedListenerId = $null
        RootPassword = $null; PendingRootPassword = $null; AppPassword = $null
    }
}

function Get-AcceptanceLaunchState($Launch) {
    if ($Launch.Process.HasExited) { return 'LAUNCH_PROCESS_EXITED' }
    try { $image = $Launch.Process.MainModule.FileName }
    catch {
        if ($Launch.Process.HasExited) { return 'LAUNCH_PROCESS_EXITED' }
        throw 'PROCESS_IMAGE_UNAVAILABLE'
    }
    if ($image -ine $Launch.Executable) { throw 'PROCESS_IMAGE_MISMATCH' }
    return 'RUNNING'
}

function Get-AcceptanceListeners([int]$Port) {
    $lines = @(netstat.exe -ano -p tcp)
    if ($LASTEXITCODE -ne 0) { throw 'LISTENER_NETSTAT_FAILED' }
    Get-AcceptanceTcpRows $lines $Port
}

function Wait-AcceptanceListener($Launch, [ValidateRange(1,60)][int]$TimeoutSeconds = 20) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $exitObserved = $false
    do {
        if ((Get-AcceptanceLaunchState $Launch) -eq 'LAUNCH_PROCESS_EXITED' -and -not $exitObserved) {
            $exitObserved = $true
            Write-Verbose 'LAUNCH_PROCESS_EXITED; waiting for independently verified loopback listener.'
        }
        $rows = @(Get-AcceptanceListeners $Launch.Port)
        if ($rows.Count -gt 0) {
            if ($rows.Count -ne 1 -or $rows[0].Endpoint -cne "127.0.0.1:$($Launch.Port)") {
                throw 'LISTENER_IDENTITY_MISMATCH: expected exactly one loopback listener'
            }
            if (Test-Path -LiteralPath $Launch.PidFile) {
                Assert-AcceptanceLiveListener $Launch
                return
            }
        }
        if ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) { Start-Sleep -Milliseconds 100 }
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    if ($exitObserved) { throw 'LAUNCH_PROCESS_EXITED: verified listener timeout' }
    throw 'LISTENER_IDENTITY_MISMATCH: verified listener timeout'
}

function Assert-AcceptanceProcessEvidence($Launch, $Listener, [int]$RecordedId, [datetime]$PidWrittenUtc) {
    if (-not $Launch.PortWasFree) { throw 'LISTENER NO_FREE_PORT_EVIDENCE' }
    if ($PidWrittenUtc -lt $Launch.LaunchUtc -or $RecordedId -ne $Listener.Id) { throw 'LISTENER PID_FILE_MISMATCH' }
    if ($Listener.HasExited -or $Listener.StartTime.ToUniversalTime() -lt $Launch.LaunchUtc) { throw 'LISTENER PROCESS_NOT_FRESH' }
    if ($Listener.MainModule.FileName -ine $Launch.Executable) { throw 'LISTENER IMAGE_MISMATCH' }
}

function Get-V2ProcessRecord([int]$ProcessId) {
    try {
        $record = Get-CimInstance -ClassName Win32_Process -Filter "ProcessId=$ProcessId" -ErrorAction Stop
        if (-not $record -or -not $record.CommandLine -or -not $record.ExecutablePath -or -not $record.CreationDate) {
            throw 'Missing process metadata'
        }
        $record
    }
    catch { throw 'LISTENER_PROCESS_METADATA_UNAVAILABLE' }
}

function Assert-V2ListenerLineage($Launch, $Listener, $ParentRecord, $ListenerRecord) {
    if ($ListenerRecord.ParentProcessId -ne $Launch.Process.Id -or
        $ParentRecord.ProcessId -ne $Launch.Process.Id -or $ListenerRecord.ProcessId -ne $Listener.Id) {
        throw 'LISTENER_PARENT_MISMATCH'
    }
    foreach ($pair in @(@($ParentRecord,$Launch.Process),@($ListenerRecord,$Listener))) {
        $record = $pair[0]
        $process = $pair[1]
        if ($record.ExecutablePath -ine $Launch.Executable) { throw 'LISTENER_LINEAGE_IMAGE_MISMATCH' }
        # CIM has coarser timestamp precision than the retained Windows process handle.
        if ([Math]::Abs(($record.CreationDate.ToUniversalTime() - $process.StartTime.ToUniversalTime()).TotalMilliseconds) -ge 1) {
            throw 'LISTENER_LINEAGE_TIME_MISMATCH'
        }
        $options = [regex]::Matches($record.CommandLine, '(?i)(?:^|\s)--datadir(?:=|\s+)(?:"([^"]+)"|([^\s"]+))(?=\s|$)')
        if ($options.Count -ne 1) { throw 'LISTENER_LINEAGE_DATADIR_MISMATCH' }
        $actual = $options[0].Groups[1].Value + $options[0].Groups[2].Value
        if (-not [IO.Path]::IsPathRooted($actual) -or
            [IO.Path]::GetFullPath($actual).TrimEnd('\') -ine $Launch.DataDir) {
            throw 'LISTENER_LINEAGE_DATADIR_MISMATCH'
        }
    }
    if ($Listener.StartTime.ToUniversalTime() -lt $Launch.Process.StartTime.ToUniversalTime()) {
        throw 'LISTENER_LINEAGE_TIME_MISMATCH'
    }
}

function Get-V2FailureCode($ErrorRecord) {
    $message = $ErrorRecord.Exception.Message
    if ($message -cmatch '^(?:V2_[A-Z_]+|PROCESS_[A-Z_]+|LAUNCH_[A-Z_]+|LISTENER(?:_[A-Z_]+| [A-Z_]+)|SERVER [A-Z_]+|SHUTDOWN_[A-Z_]+)(?=:|$)') {
        return $Matches[0]
    }
    'V2_UNCLASSIFIED_FAILURE'
}

function Assert-AcceptanceLiveListener($Launch) {
    $listener = $null
    try {
        $rows = @(Get-AcceptanceListeners $Launch.Port)
        if ($rows.Count -ne 1 -or $rows[0].Endpoint -cne "127.0.0.1:$($Launch.Port)") {
            throw 'LISTENER_ENDPOINT_MISMATCH'
        }
        $owner = $rows[0].Owner
        $Launch.ObservedListenerId = $owner
        try { $pidItem = Get-Item -LiteralPath $Launch.PidFile -ErrorAction Stop }
        catch { throw 'LISTENER_PID_FILE_UNAVAILABLE' }
        if ($pidItem.PSIsContainer -or ($pidItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            $pidItem.Length -gt 32) { throw 'LISTENER PID_FILE_INVALID' }
        $recordedId = 0
        if (-not [int]::TryParse([IO.File]::ReadAllText($pidItem.FullName).Trim(), [ref]$recordedId)) { throw 'LISTENER PID_FILE_INVALID' }
        $listener = $Launch.Listener
        if ($listener -and $listener.Id -ne $owner) { throw 'LISTENER PID_CHANGED' }
        try {
            if (-not $listener) { $listener = Get-Process -Id $owner -ErrorAction Stop }
            [void]$listener.Handle
        }
        catch { throw 'LISTENER_HANDLE_UNAVAILABLE' }
        Assert-AcceptanceProcessEvidence $Launch $listener $recordedId $pidItem.LastWriteTimeUtc
        $observedStart = $listener.StartTime.ToUniversalTime()
        if ($Launch.ListenerStartedUtc -and $observedStart -ne $Launch.ListenerStartedUtc) {
            throw 'LISTENER_START_TIME_CHANGED'
        }
        if ($listener.Id -eq $Launch.Process.Id -and $observedStart -ne $Launch.LaunchStartedUtc) {
            throw 'LISTENER_START_TIME_CHANGED'
        }
        if ($listener.Id -ne $Launch.Process.Id -and -not $Launch.Listener) {
            if ($Launch.Process.HasExited -or $Launch.Process.StartTime.ToUniversalTime() -ne $Launch.LaunchStartedUtc) {
                throw 'LISTENER_PARENT_UNAVAILABLE'
            }
            Assert-V2ListenerLineage $Launch $listener (Get-V2ProcessRecord $Launch.Process.Id) (Get-V2ProcessRecord $listener.Id)
        }
        $current = @(Get-AcceptanceListeners $Launch.Port)
        if ($current.Count -ne 1 -or $current[0].Owner -ne $owner -or
            $current[0].Endpoint -cne $rows[0].Endpoint -or $listener.HasExited) { throw 'LISTENER PID_CHANGED' }
        $Launch.Listener = $listener
        $Launch.ListenerStartedUtc = $observedStart
    }
    catch {
        if ($listener -and -not $Launch.Listener) { $listener.Dispose() }
        throw (Get-V2FailureCode $_)
    }
}

function Assert-AcceptanceServerIdentity($Launch, [string]$ObservedUuid, [int]$ObservedPort, [string]$ObservedDataDir) {
    if ($ObservedUuid -ine $Launch.Uuid) { throw 'SERVER UUID_MISMATCH' }
    if ($ObservedPort -ne $Launch.Port) { throw 'SERVER PORT_MISMATCH' }
    if ([IO.Path]::GetFullPath($ObservedDataDir.Replace('/', '\')).TrimEnd('\') -ine $Launch.DataDir) {
        throw 'SERVER DATADIR_MISMATCH'
    }
}
function Confirm-AcceptanceMySql($Launch) {
    $expectedImage = 'C:\Program Files\MySQL\MySQL Server 8.0\bin\mysqld.exe'
    $root = Split-Path $Launch.DataDir -Parent
    if ($Launch.Port -ne 33386 -or $Launch.Executable -ine $expectedImage -or
        (Split-Path $root -Parent) -ine [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') -or
        (Split-Path $root -Leaf) -cnotmatch '^earlycare-three-way-v2-[a-f0-9]{32}$' -or
        $Launch.DataDir -ine (Join-Path $root 'data') -or
        $Launch.PidFile -ine (Join-Path $Launch.DataDir 'acceptance-instance.pid')) { throw 'V2_LAUNCH_IDENTITY_REJECTED' }
    Assert-V2Executable $expectedImage
    Assert-AcceptanceLiveListener $Launch
    $auto = Get-Item -LiteralPath (Join-Path $Launch.DataDir 'auto.cnf') -ErrorAction Stop
    if ($auto.PSIsContainer -or ($auto.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'SERVER AUTO_CNF_INVALID' }
    $liveUuid = @(Get-Content -LiteralPath $auto.FullName | Where-Object { $_ -match '^server-uuid=' })
    if ($liveUuid.Count -ne 1 -or $liveUuid[0] -ine ('server-uuid=' + $Launch.Uuid)) { throw 'SERVER AUTO_CNF_CHANGED' }
    $reply = Invoke-V2MySqlClient $Launch 'mysql.exe' '--batch --raw --skip-column-names' 'SELECT @@server_uuid,@@port,@@datadir;'
    $values = @($reply.Trim() -split "`t")
    if ($values.Count -ne 3) { throw 'SERVER IDENTITY_FORMAT' }
    Assert-AcceptanceServerIdentity $Launch $values[0] $values[1] $values[2]
    Assert-AcceptanceLiveListener $Launch
}

function Assert-V2Executable([string]$Path) {
    $image = Get-Item -LiteralPath $Path -ErrorAction Stop
    if ($image.PSIsContainer -or ($image.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $image.VersionInfo.FileVersionRaw -ne [version]'8.0.46.0') { throw 'MYSQL_IMAGE_INVALID' }
}

function New-V2AcceptanceMySql {
    if ($script:V2PendingRecovery) { throw 'V2_PENDING_RECOVERY' }
    if ([IO.DriveInfo]::new('C').AvailableFreeSpace -lt 3GB) { throw 'DISK_SPACE_LOW' }
    if (@(Get-AcceptanceListeners 33386).Count) { throw 'LISTENER PORT_OCCUPIED' }
    $exe = 'C:\Program Files\MySQL\MySQL Server 8.0\bin\mysqld.exe'
    Assert-V2Executable $exe
    [void](Get-V2ProcessRecord $PID)
    $temp = Get-Item -LiteralPath $env:TEMP -ErrorAction Stop
    for ($part = $temp; $part; $part = $part.Parent) {
        if ($part.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'TEMP_REPARSE_POINT' }
    }
    $root = Join-Path $temp.FullName ('earlycare-three-way-v2-' + [Guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory -Path $root -ErrorAction Stop)
    $data = Join-Path $root 'data'
    $init = [Diagnostics.ProcessStartInfo]::new($exe, ('--no-defaults --initialize --console --datadir="{0}"' -f $data))
    $init.UseShellExecute = $false
    $init.CreateNoWindow = $true
    $init.RedirectStandardError = $true
    $init.RedirectStandardOutput = $true
    $process = [Diagnostics.Process]::Start($init)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        Wait-V2ProcessOutput $process @($stdout, $stderr) 120000 'MYSQL_INITIALIZATION'
        $matchesFound = [regex]::Matches($stderr.GetAwaiter().GetResult() + $stdout.GetAwaiter().GetResult(),
            'temporary password is generated for root@localhost: (?<secret>\S+)')
        if ($matchesFound.Count -ne 1) { throw 'MYSQL_BOOTSTRAP_CREDENTIAL_UNAVAILABLE' }
        $bootstrap = $matchesFound[0].Groups['secret'].Value
    }
    finally { Close-V2OwnedChild $process 'MYSQL_INITIALIZATION' }

    $launch = Start-AcceptanceMySql $root
    $launch.RootPassword = ConvertTo-SecureString $bootstrap -AsPlainText -Force
    # Retain evidence and credentials in memory if identity cannot be established now.
    $script:V2PendingRecovery = $launch
    $stage = 'LAUNCH_IDENTITY'
    try {
        try {
            [void]$launch.Process.Handle
            $launch.LaunchStartedUtc = $launch.Process.StartTime.ToUniversalTime()
        }
        catch { throw 'LAUNCH_HANDLE_UNAVAILABLE' }
        Wait-AcceptanceListener $launch
        $stage = 'BOOTSTRAP'
        $launch.AppPassword = ConvertTo-SecureString (New-V2Password) -AsPlainText -Force
        $rootPassword = New-V2Password
        $launch.PendingRootPassword = ConvertTo-SecureString $rootPassword -AsPlainText -Force
        [void](Invoke-V2MySqlClient $launch 'mysql.exe' '--connect-expired-password' ("ALTER USER 'root'@'localhost' IDENTIFIED BY '{0}';" -f $rootPassword))
        $launch.RootPassword.Dispose()
        $launch.RootPassword = $launch.PendingRootPassword
        $launch.PendingRootPassword = $null
        Confirm-AcceptanceMySql $launch
        $sql = @"
CREATE USER 'parent_acceptance_app'@'127.0.0.1' IDENTIFIED BY '$([Net.NetworkCredential]::new('', $launch.AppPassword).Password)';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, DROP, INDEX, REFERENCES ON ``earlycare\_three\_way\_v2\_acceptance\_synthetic``.* TO 'parent_acceptance_app'@'127.0.0.1';
"@
        [void](Invoke-V2MySqlClient $launch 'mysql.exe' '' $sql)
        $script:V2PendingRecovery = $null
        $launch
    }
    catch { Complete-V2FailedLaunch $launch $stage (Get-V2FailureCode $_) }
}

function Complete-V2FailedLaunch($Launch, [string]$Stage, [string]$Code) {
    $result = 'RETAINED'
    $cleanupCode = 'LISTENER_NOT_VERIFIED'
    if ($Launch.Listener) {
        try {
            Stop-V2AcceptanceMySql $Launch
            $script:V2PendingRecovery = $null
            $result = 'STOPPED'
            $cleanupCode = 'SHUTDOWN_CONFIRMED'
        }
        catch { $cleanupCode = Get-V2FailureCode $_ }
    }
    throw "V2_STARTUP_FAILED: stage=$Stage; code=$Code; cleanup=$result; cleanupCode=$cleanupCode; launchPid=$($Launch.Process.Id); observedPid=$($Launch.ObservedListenerId); datadir=$($Launch.DataDir)"
}

function Stop-V2AcceptanceMySql($Launch) {
    if ($Launch.Port -ne 33386 -or -not $Launch.Listener) { throw 'SHUTDOWN_IDENTITY_MISSING' }
    Confirm-AcceptanceMySql $Launch
    [void](Invoke-V2MySqlClient $Launch 'mysqladmin.exe' 'shutdown' '')
    if (-not $Launch.Listener.WaitForExit(15000) -or @(Get-AcceptanceListeners 33386).Count) {
        throw 'SHUTDOWN_NOT_CONFIRMED'
    }
    $Launch.RootPassword.Dispose()
    if ($Launch.PendingRootPassword) { $Launch.PendingRootPassword.Dispose(); $Launch.PendingRootPassword = $null }
    if ($Launch.AppPassword) { $Launch.AppPassword.Dispose() }
    $Launch.RootPassword = $null
    $Launch.AppPassword = $null
    if ([object]::ReferenceEquals($script:V2PendingRecovery, $Launch)) { $script:V2PendingRecovery = $null }
}

function Assert-V2AcceptanceMode([string[]]$Mode) {
    if (($Mode -ccontains '--schema-only' -or $Mode -ccontains '--medical-entry' -or $Mode -ccontains '--three-party-flow' -or $Mode -ccontains '--verify-persistence' -or $Mode -ccontains '--verify-forms-persistence') -and $Mode.Count -ne 1) { throw 'V2_UNSAFE_TEST_MODE' }
    foreach ($flag in $Mode) {
        if ($flag -cnotin @('--forms','--structured-checks','--verify-persistence','--verify-forms-persistence','--schema-only','--medical-entry','--three-party-flow')) {
            throw 'V2_UNSAFE_TEST_MODE'
        }
    }
}

function Resolve-V2HostOutput([string]$HostOutput, [string]$ExpectedHostSha256) {
    if ($HostOutput -cnotin @('v2-di-offline','cookie-fix-check','three-party-flow') -or $ExpectedHostSha256 -cnotmatch '^[0-9A-Fa-f]{64}$') {
        throw 'V2_HOST_OUTPUT_REJECTED'
    }
    if ($HostOutput -ceq 'cookie-fix-check' -and
        $ExpectedHostSha256 -ine '2C499941A7E3158530E79B4F290D4D81D8B72D43760D550802E437C8A99643A5') {
        throw 'V2_HOST_HASH_MISMATCH'
    }
    $workspace = 'C:\Users\Rache\source\repos\ashley191919\Smart-Early-Intervention-Care-System-three-way-integration-v2'
    $testRoot = Join-Path $workspace 'tests/ParentMvpAcceptance'
    if (-not $PSScriptRoot -or [IO.Path]::GetFullPath($PSScriptRoot) -ine $testRoot.Replace('/', [IO.Path]::DirectorySeparatorChar)) {
        throw 'V2_HOST_WORKTREE_REJECTED'
    }
    $relativeOutput = if ($HostOutput -ceq 'three-party-flow') { 'bin/v2-staff-offline/three-party-flow' } elseif ($HostOutput -ceq 'cookie-fix-check') { 'bin/v2-staff-offline/cookie-fix-check' } else { 'bin/v2-di-offline' }
    $output = Join-Path $testRoot $relativeOutput
    for ($part = [IO.DirectoryInfo]::new($output); $part; $part = $part.Parent) {
        if (-not $part.Exists) { throw 'V2_HOST_OUTPUT_MISSING' }
        if ($part.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'V2_HOST_REPARSE_POINT' }
    }

    $files = @('ParentMvpAcceptance.dll','ParentMvpAcceptance.deps.json','ParentMvpAcceptance.runtimeconfig.json',
        'EarlyInterventionCare.Api.dll','Microsoft.AspNetCore.TestHost.dll','MySqlConnector.dll',
        'Pomelo.EntityFrameworkCore.MySql.dll','MailKit.dll')
    $hashes = foreach ($name in $files) {
        $path = Join-Path $output $name
        $file = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        if (-not $file -or $file.PSIsContainer -or $file.Length -eq 0) { throw "V2_HOST_DEPENDENCY_MISSING: $name" }
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "V2_HOST_REPARSE_POINT: $name" }
        $sha = (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash
        if ($name -eq 'ParentMvpAcceptance.dll' -and $sha -ine $ExpectedHostSha256) { throw 'V2_HOST_HASH_MISMATCH' }
        "$name=$sha"
    }
    [pscustomobject]@{
        Name = $HostOutput
        ExpectedSha256 = $ExpectedHostSha256
        Dll = Join-Path $output 'ParentMvpAcceptance.dll'
        Fingerprint = $hashes -join '|'
    }
}

function Invoke-V2AcceptanceHost($Launch, [string[]]$Mode = @(), $VerifiedHostOutput = $null) {
    Assert-V2AcceptanceMode $Mode
    Confirm-AcceptanceMySql $Launch
    if ($Mode -ccontains '--medical-entry' -and $VerifiedHostOutput.Name -cne 'cookie-fix-check') {
        throw 'V2_HOST_OUTPUT_MODE_MISMATCH'
    }
    if ($Mode -ccontains '--three-party-flow' -and $VerifiedHostOutput.Name -cne 'three-party-flow') { throw 'V2_HOST_OUTPUT_MODE_MISMATCH' }
    if ($VerifiedHostOutput) {
        $current = Resolve-V2HostOutput $VerifiedHostOutput.Name $VerifiedHostOutput.ExpectedSha256
        if ($current.Dll -ine $VerifiedHostOutput.Dll -or $current.Fingerprint -cne $VerifiedHostOutput.Fingerprint) {
            throw 'V2_HOST_OUTPUT_CHANGED'
        }
        $dll = $current.Dll
    }
    else { $dll = Join-Path $PSScriptRoot 'bin/Release/net8.0/ParentMvpAcceptance.dll' }
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'ACCEPTANCE_BUILD_REQUIRED' }
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = (Get-Command dotnet.exe -CommandType Application -ErrorAction Stop).Source
    $start.WorkingDirectory = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
    $start.UseShellExecute = $false
    $start.Arguments = '"{0}" --v2-isolated {1}' -f $dll, ($Mode -join ' ')
    $start.EnvironmentVariables['EARLYCARE_V2_ACCEPTANCE_ENV'] = 'ThreeWayV2Acceptance'
    $start.EnvironmentVariables['EARLYCARE_V2_RUN_ID'] = (Split-Path (Split-Path $Launch.DataDir -Parent) -Leaf).Substring('earlycare-three-way-v2-'.Length)
    $start.EnvironmentVariables['EARLYCARE_V2_MYSQL_UUID'] = $Launch.Uuid
    $start.EnvironmentVariables['EARLYCARE_V2_MYSQL_PID'] = [string]$Launch.Listener.Id
    $start.EnvironmentVariables['EARLYCARE_V2_MYSQL_START_TICKS'] = [string]$Launch.Listener.StartTime.ToUniversalTime().Ticks
    $start.EnvironmentVariables['EARLYCARE_PARENT_ACCEPTANCE_CONNECTION'] = 'Server=127.0.0.1;Port=33386;Database=earlycare_three_way_v2_acceptance_synthetic;User ID=parent_acceptance_app;Pooling=false'
    $start.EnvironmentVariables['EARLYCARE_V2_MYSQL_PASSWORD'] = [Net.NetworkCredential]::new('', $Launch.AppPassword).Password
    foreach ($name in @('EARLYCARE_PARENT_ACCEPTANCE_SMTP_EMAIL','MYSQL_PWD','MYSQL_TEST_LOGIN_FILE')) {
        $start.EnvironmentVariables.Remove($name)
    }
    $hostProcess = [Diagnostics.Process]::Start($start)
    try {
        if (-not $hostProcess.WaitForExit(300000)) { throw 'V2_ACCEPTANCE_HOST_TIMEOUT' }
        if ($hostProcess.ExitCode -ne 0) { throw 'V2_ACCEPTANCE_HOST_FAILED' }
    }
    finally { Close-V2OwnedChild $hostProcess 'V2_ACCEPTANCE_HOST' }
}

function New-V2Password {
    $buffer = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($buffer); 'Aa1!' + [Convert]::ToBase64String($buffer) }
    finally { $rng.Dispose(); [Array]::Clear($buffer, 0, $buffer.Length) }
}

function Invoke-V2MySqlClient($Launch, [string]$Client, [string]$Flags, [string]$Sql) {
    if ($Launch.Port -ne 33386 -or -not $Launch.RootPassword -or $Client -notin @('mysql.exe','mysqladmin.exe')) {
        throw 'V2_CLIENT_TARGET_REJECTED'
    }
    Assert-AcceptanceLiveListener $Launch
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = Join-Path (Split-Path $Launch.Executable -Parent) $Client
    Assert-V2Executable $start.FileName
    $start.Arguments = '--no-defaults --protocol=TCP --host=127.0.0.1 --port=33386 --user=root --connect-timeout=5 ' + $Flags
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $login = Join-Path (Split-Path $Launch.DataDir -Parent) 'intentionally-absent.mylogin.cnf'
    if (Test-Path -LiteralPath $login) { throw 'CLIENT LOGIN_FILE_PRESENT' }
    $start.EnvironmentVariables['MYSQL_TEST_LOGIN_FILE'] = $login
    # Use only the child environment. Password prompting can use the console, and option files persist.
    $start.EnvironmentVariables['MYSQL_PWD'] = [Net.NetworkCredential]::new('', $Launch.RootPassword).Password
    try { $process = [Diagnostics.Process]::Start($start) }
    finally { $start.EnvironmentVariables.Remove('MYSQL_PWD') }
    try {
        $out = $process.StandardOutput.ReadToEndAsync()
        $err = $process.StandardError.ReadToEndAsync()
        if ($Sql) { $process.StandardInput.WriteLine($Sql) }
        $process.StandardInput.Close()
        Wait-V2ProcessOutput $process @($out, $err) 15000 'V2_CLIENT'
        [void]$err.GetAwaiter().GetResult()
        $out.GetAwaiter().GetResult()
    }
    finally { Close-V2OwnedChild $process 'V2_CLIENT' }
}

function Wait-V2ProcessOutput($Process, [Threading.Tasks.Task[]]$Streams, [int]$TimeoutMs, [string]$Stage) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    if (-not $Process.WaitForExit($TimeoutMs)) { throw ($Stage + '_TIMEOUT') }
    if ($Process.ExitCode -ne 0) { throw ($Stage + '_FAILED') }
    $remaining = [Math]::Max(0, $TimeoutMs - [int]$timer.ElapsedMilliseconds)
    if (-not [Threading.Tasks.Task]::WaitAll($Streams, $remaining)) { throw ($Stage + '_OUTPUT_TIMEOUT') }
}

function Close-V2OwnedChild($Process, [string]$Stage) {
    # Only receives the retained Process.Start object for this client, initializer or test host.
    $childId = $Process.Id
    try {
        if (-not $Process.HasExited) {
            try { $Process.Kill() }
            catch { if (-not $Process.HasExited) { throw } }
            if (-not $Process.WaitForExit(5000)) { throw 'Child is still running' }
        }
    }
    catch { throw ($Stage + "_CHILD_CLEANUP_FAILED: PID=$childId") }
    finally { $Process.Dispose() }
}

function Invoke-V2AcceptanceRun([string[]]$Mode = @(), [ValidateSet('Parent','Teacher')][string]$PersistenceTrack,
    [ValidateSet('v2-di-offline','cookie-fix-check','three-party-flow')][string]$HostOutput, [string]$ExpectedHostSha256) {
    Assert-V2AcceptanceMode $Mode
    if ($Mode -ccontains '--verify-persistence' -or $Mode -ccontains '--verify-forms-persistence' -or
        ($PersistenceTrack -and $Mode.Count -gt 0)) { throw 'V2_UNSAFE_TEST_MODE' }
    if ($PersistenceTrack -eq 'Teacher') { $Mode = @('--forms','--structured-checks') }
    $verifiedHost = $null
    if ($PersistenceTrack -or $Mode -ccontains '--medical-entry' -or $Mode -ccontains '--three-party-flow') {
        $requiredOutput = if ($PersistenceTrack) { 'v2-di-offline' } elseif ($Mode -ccontains '--three-party-flow') { 'three-party-flow' } else { 'cookie-fix-check' }
        if ($HostOutput -cne $requiredOutput) { throw 'V2_HOST_OUTPUT_MODE_MISMATCH' }
        $verifiedHost = Resolve-V2HostOutput $HostOutput $ExpectedHostSha256
    }
    elseif ($HostOutput -or $ExpectedHostSha256) { throw 'V2_HOST_OUTPUT_REQUIRES_PERSISTENCE_TRACK' }
    $launch = New-V2AcceptanceMySql
    try {
        Invoke-V2AcceptanceHost $launch $Mode $verifiedHost
        if ($PersistenceTrack -eq 'Parent') {
            Invoke-V2AcceptanceHost $launch @('--verify-persistence') $verifiedHost
        }
        if ($PersistenceTrack -eq 'Teacher') {
            Invoke-V2AcceptanceHost $launch @('--verify-forms-persistence') $verifiedHost
        }
    }
    finally {
        try { Stop-V2AcceptanceMySql $launch }
        catch { throw "V2_SHUTDOWN_NOT_CONFIRMED: listener PID=$($launch.Listener.Id); datadir=$($launch.DataDir)" }
    }
}
