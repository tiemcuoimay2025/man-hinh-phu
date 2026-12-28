using System;
using System.Runtime.InteropServices;

namespace SecondScreen
{
    // Use the NVIDIA driver in System32. Never resolve native code in the current directory.
    internal sealed class GpuMonitor : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] private struct Utilization { public uint Gpu, Memory; }
        [StructLayout(LayoutKind.Sequential)] private struct Memory { public ulong Total, Free, Used; }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
        private static extern int nvmlInit_v2();
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
        private static extern int nvmlShutdown();
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
        private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
        private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization utilization);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
        private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory memory);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
        private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint value);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
        private static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint value);

        private readonly object gate = new object();
        private IntPtr device;
        private bool initialized, unavailable, closed;

        public MachineSample Read()
        {
            lock (gate)
            {
                if (closed || unavailable) return null;
                try
                {
                    if (!initialized) initialized = nvmlInit_v2() == 0;
                    if (!initialized) return null;
                    if (device == IntPtr.Zero && nvmlDeviceGetHandleByIndex_v2(0, out device) != 0)
                    { Release(); return null; }
                    var sample = new MachineSample();
                    Utilization usage;
                    Memory memory;
                    uint value;
                    if (nvmlDeviceGetUtilizationRates(device, out usage) == 0) sample.Gpu = usage.Gpu;
                    if (nvmlDeviceGetMemoryInfo(device, out memory) == 0 && memory.Total > 0 && memory.Used <= memory.Total)
                    { sample.GpuTotal = memory.Total / 1073741824.0; sample.GpuUsed = memory.Used / 1073741824.0; }
                    if (nvmlDeviceGetTemperature(device, 0, out value) == 0) sample.Temperature = value;
                    if (nvmlDeviceGetFanSpeed(device, out value) == 0) sample.Fan = value;
                    if (sample.Gpu.HasValue || sample.Temperature.HasValue || sample.GpuTotal.HasValue) return sample;
                    Release();
                    return null;
                }
                catch (Exception error)
                {
                    if (!(error is DllNotFoundException || error is EntryPointNotFoundException || error is BadImageFormatException)) throw;
                    unavailable = true;
                    Release();
                    return null;
                }
            }
        }
        private void Release()
        {
            device = IntPtr.Zero;
            if (!initialized) return;
            initialized = false;
            try { nvmlShutdown(); } catch (EntryPointNotFoundException) { }
        }
        public void Dispose() { lock (gate) { closed = true; Release(); } }
    }
}
