// Mot ban chay duy nhat (toi uu RAM 27/12/2026): Mutex theo nguoi dung,
// ban hai kich hoat ban dau qua EventWaitHandle roi thoat, khong mo Hub thu hai.
using System.Threading;

namespace MuseHub;

public static class SingleInstance
{
    private const string MutexName = @"Local\MuseHub.SingleInstance";
    private const string SignalName = @"Local\MuseHub.ActivateFirst";
    private static Mutex? _mutex;
    private static EventWaitHandle? _signal;

    /// <summary>Tra true neu day la ban dau; false neu da co ban chay
    /// (da kich hoat ban dau, ban nay phai thoat ngay).</summary>
    public static bool TryAcquire()
    {
        bool createdNew;
        try
        {
            _mutex = new Mutex(initiallyOwned: true, MutexName, out createdNew);
        }
        catch (AbandonedMutexException)
        {
            // 1.1.59: ban cu bi End task/kill de lai mutex bo hoang;
            // ban nay da giu mutex, coi nhu ban dau, khong chet im lang.
            StartupLog.Write("Mutex bo hoang tu ban cu bi kill: ban nay tiep quan.");
            _signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
            return true;
        }
        if (!createdNew)
        {
            try
            {
                using var signal = EventWaitHandle.OpenExisting(SignalName);
                signal.Set();
            }
            catch { /* ban dau chua kip dung nghe: van thoat, khong mo ban hai */ }
            return false;
        }
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        return true;
    }

    /// <summary>Ban dau nghe tin kich hoat tu ban hai, dua cua so len truoc.</summary>
    public static void StartListening(Action onActivate)
    {
        if (_signal is null)
            _signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        var signal = _signal;
        var thread = new Thread(() =>
        {
            while (true)
            {
                signal.WaitOne();
                onActivate();
            }
        })
        { IsBackground = true, Name = "MuseHub.SingleInstance" };
        thread.Start();
    }
}
