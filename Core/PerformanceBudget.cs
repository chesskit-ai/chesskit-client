using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ChessKit;

// The parent job must exist before launching engines. Its rate applies to
// their combined CPU time, including grandchildren and concurrent searches.
internal static class PerformanceBudget
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rate { internal uint Flags, Hundredths; }
    [DllImport("kernel32", SetLastError=true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, IntPtr name);
    [DllImport("kernel32", SetLastError=true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref Rate info, uint size);
    [DllImport("kernel32", SetLastError=true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    private static SafeFileHandle? appJob;
    internal static int Cpu {get; private set;}=50;
    internal static volatile int Capture=50;
    internal static int Error {get; private set;}
    internal static int CaptureFps => (int)Math.Round(Capture*1.2);
    private static long lastFrame;
    [DllImport("kernel32", SetLastError=true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(IntPtr attributes,IntPtr name,uint flags,uint access);
    [DllImport("kernel32", SetLastError=true)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long due,int period,IntPtr callback,IntPtr arg,bool resume);
    [DllImport("kernel32")]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle,uint ms);
    // High resolution for this timer only, without changing the system timer period.
    private static readonly Lazy<SafeWaitHandle> frameTimer=new(()=>CreateWaitableTimerExW(IntPtr.Zero,IntPtr.Zero,2,0x100002));

    private static void Configure(SafeFileHandle job,int percent)
    {
        var rate=new Rate{Flags=5,Hundredths=(uint)Math.Clamp(percent,1,100)*100};
        if(!SetInformationJobObject(job,15,ref rate,(uint)Marshal.SizeOf<Rate>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    internal static SafeFileHandle Attach(Process process,int percent)
    {
        var job=CreateJobObjectW(IntPtr.Zero,IntPtr.Zero);
        try
        {
            if(job.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
            Configure(job,percent);
            if(!AssignProcessToJobObject(job,process.Handle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return job;
        }
        catch { job.Dispose(); throw; }
    }

    internal static void Start(AppSettings settings)
    {
        Capture=Math.Clamp(settings.GpuCapturePercent,10,100);
        SetCpu(settings.CpuLimitPercent);
    }

    internal static void SetCpu(int percent)
    {
        percent=Math.Clamp(percent,10,100);
        try
        {
            if(appJob==null)
            {
                using var process=Process.GetCurrentProcess();
                appJob=Attach(process,percent);
            }
            else Configure(appJob,percent);
            Cpu=percent;
            Error=0;
        }
        catch(Win32Exception ex)
        {
            Error=ex.NativeErrorCode;
            Trace.TraceWarning($"Shared CPU rate control unavailable: {Error}");
        }
    }

    // Serialized by ScreenCapture._gpuLock, before acquiring any DXGI frame.
    // Limits capture requests, not the utilization of third-party GPU engines.
    internal static void PaceDxgi()
    {
        var interval=(long)Math.Ceiling((double)Stopwatch.Frequency/CaptureFps);
        long left;
        while((left=lastFrame+interval-Stopwatch.GetTimestamp())>0)
        {
            long due=-Math.Max(1,left*TimeSpan.TicksPerSecond/Stopwatch.Frequency);
            var timer=frameTimer.Value;
            if(timer.IsInvalid || !SetWaitableTimer(timer,ref due,0,IntPtr.Zero,IntPtr.Zero,false)
                || WaitForSingleObject(timer,120)!=0)
                Thread.Sleep((int)Math.Ceiling(1000d*left/Stopwatch.Frequency));
        }
        lastFrame=Stopwatch.GetTimestamp();
    }
}

internal readonly record struct OpponentLimits(int CpuShare,int Threads,int Hash)
{
    internal static int MaxThreads=>Math.Clamp(Environment.ProcessorCount,1,64);
    internal static OpponentLimits Read(AppSettings s)=>new(Math.Clamp(s.MatchCpuShare,10,100),
        Math.Clamp(s.MatchThreads,1,MaxThreads),Math.Clamp(s.MatchHash,1,1024));
}
