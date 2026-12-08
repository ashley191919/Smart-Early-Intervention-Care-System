[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('07','11')][string]$Team,
    [ValidatePattern('^[a-f0-9]{64}$')][string]$ChallengeId
)

$ErrorActionPreference = 'Stop'
$mailbox = 'D:\EarlyCare\FinalAcceptance-d7965899\isolated-1895aaaf76\synthetic-otp'
$email = "parent-$Team@example.invalid"
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $recipient = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($email))
} finally {
    $sha.Dispose()
}

$file = Join-Path $mailbox (([BitConverter]::ToString($recipient) -replace '-','') + '.dpapi')
Add-Type -AssemblyName System.Security
$bytes = [Security.Cryptography.ProtectedData]::Unprotect(
    [IO.File]::ReadAllBytes($file), $recipient, [Security.Cryptography.DataProtectionScope]::CurrentUser)
try {
    $message = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
    if ($message.Email -cne $email -or $message.Code -cnotmatch '^[0-9]{6}$') {
        throw 'SYNTHETIC_OTP_INVALID_RECIPIENT_OR_ENVELOPE'
    }
    if ($ChallengeId -and $message.ChallengeId -cne $ChallengeId) {
        throw 'SYNTHETIC_OTP_CHALLENGE_MISMATCH'
    }
    if ([DateTimeOffset]::Parse($message.ExpiresAt) -le [DateTimeOffset]::UtcNow) {
        throw 'SYNTHETIC_OTP_EXPIRED'
    }
    ConvertTo-SecureString $message.Code -AsPlainText -Force
} finally {
    [Array]::Clear($bytes, 0, $bytes.Length)
}
