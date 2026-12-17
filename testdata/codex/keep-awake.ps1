param([Parameter(Mandatory = $true)][string]$StopFile)

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class CodexExecutionState {
    [DllImport("kernel32.dll")]
    public static extern uint SetThreadExecutionState(uint esFlags);
    public static void KeepAwake() { SetThreadExecutionState(0x80000001u); }
    public static void Restore() { SetThreadExecutionState(0x80000000u); }
}
'@
try {
    [CodexExecutionState]::KeepAwake()
    while (-not (Test-Path -LiteralPath $StopFile)) { Start-Sleep -Seconds 30 }
} finally {
    [CodexExecutionState]::Restore()
}
