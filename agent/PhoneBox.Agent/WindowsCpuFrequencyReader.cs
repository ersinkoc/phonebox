#if WINDOWS
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>Reads the current aggregate CPU frequency from Windows' language-neutral Processor Information counter.</summary>
internal sealed class WindowsCpuFrequencyReader : IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;
    private static readonly UIntPtr NoUserData = UIntPtr.Zero;
    private IntPtr _query;
    private IntPtr _frequencyCounter;
    private IntPtr _performanceCounter;

    public WindowsCpuFrequencyReader()
    {
        if (PdhOpenQuery(IntPtr.Zero, NoUserData, out _query) != 0) return;
        if (PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\Processor Frequency", NoUserData, out _frequencyCounter) == 0 &&
            PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Performance", NoUserData, out _performanceCounter) == 0) return;
        PdhCloseQuery(_query);
        _query = IntPtr.Zero;
        _frequencyCounter = IntPtr.Zero;
        _performanceCounter = IntPtr.Zero;
    }

    public double? Read()
    {
        if (_query == IntPtr.Zero || _frequencyCounter == IntPtr.Zero || _performanceCounter == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return null;
        if (PdhGetFormattedCounterValue(_frequencyCounter, PdhFmtDouble, IntPtr.Zero, out var frequency) != 0 || frequency.Status > 1 ||
            PdhGetFormattedCounterValue(_performanceCounter, PdhFmtDouble, IntPtr.Zero, out var performance) != 0 || performance.Status > 1)
            return null;
        var activeMhz = frequency.Value * performance.Value / 100d;
        return double.IsFinite(activeMhz) && activeMhz is >= 100 and <= 10000 ? activeMhz : null;
    }

    public void Dispose()
    {
        if (_query == IntPtr.Zero) return;
        PdhCloseQuery(_query);
        _query = IntPtr.Zero;
        _frequencyCounter = IntPtr.Zero;
        _performanceCounter = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FormattedCounterValue
    {
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", ExactSpelling = true)]
    private static extern uint PdhOpenQuery(IntPtr dataSource, UIntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string counterPath, UIntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr counterType, out FormattedCounterValue value);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCloseQuery(IntPtr query);
}
#endif
