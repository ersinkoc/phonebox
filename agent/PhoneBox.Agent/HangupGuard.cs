using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>#1030: a SIGHUP that doesn't come from a closed terminal must not stop the agent.</summary>
public static class HangupGuard
{
    public static IDisposable? Install(bool hasTerminal) =>
        PosixSignalRegistration.Create(PosixSignal.SIGHUP, context => context.Cancel = true);
}
