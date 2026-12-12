using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace CpuPowerTempOverlay;

internal sealed class Tm2424FanReader : IDisposable
{
    // 来自 PawnIO.Modules 0.2.12 发布包的官方签名模块（签名长度 + 模块 + 签名）。
    private const string ModuleResourceName = "CpuPowerTempOverlay.Resources.XiaomiTm2424Fan.bin";
#if PAWNIO_DEV
    private const string PawnIoDevicePath = @"\\?\GLOBALROOT\Device\PawnIODev";
#else
    private const string PawnIoDevicePath = @"\\?\GLOBALROOT\Device\PawnIO";
#endif
    private const string ReadFunctionName = "ioctl_read_fans";
    private const int FunctionNameLength = 32;
    private const uint PawnIoDeviceType = 41394u << 16;
    private const uint LoadBinaryIoctl = PawnIoDeviceType | (0x821u << 2);
    private const uint ExecuteFunctionIoctl = PawnIoDeviceType | (0x841u << 2);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(15);

    private readonly bool _isSupportedMachine = IsSupportedMachine();
    private SafeFileHandle? _handle;
    private DateTimeOffset _nextLoadAttempt;
    private FanReadState _lastLoadFailure = FanReadState.DriverUnavailable;
    private string? _lastLoadDetail;

    public FanSensorSnapshot Read()
    {
        if (!_isSupportedMachine)
        {
            return new FanSensorSnapshot(null, null, FanReadState.UnsupportedMachine);
        }

        if (!EnsureModuleLoaded())
        {
            return new FanSensorSnapshot(null, null, _lastLoadFailure, _lastLoadDetail);
        }

        var input = new byte[FunctionNameLength];
        var functionName = System.Text.Encoding.ASCII.GetBytes(ReadFunctionName);
        Buffer.BlockCopy(functionName, 0, input, 0, Math.Min(functionName.Length, FunctionNameLength - 1));
        var output = new byte[sizeof(long) * 2];
        if (!NativeMethods.DeviceIoControl(
                _handle!,
                ExecuteFunctionIoctl,
                input,
                (uint)input.Length,
                output,
                (uint)output.Length,
                out var bytesReturned,
                IntPtr.Zero)
            || bytesReturned < output.Length)
        {
            var error = Marshal.GetLastWin32Error();
            return new FanSensorSnapshot(
                null,
                null,
                FanReadState.ReadFailed,
                new Win32Exception(error).Message);
        }

        var left = checked((int)BitConverter.ToInt64(output, 0));
        var right = checked((int)BitConverter.ToInt64(output, sizeof(long)));
        if (!IsPlausibleRpm(left) || !IsPlausibleRpm(right))
        {
            return new FanSensorSnapshot(
                null,
                null,
                FanReadState.ReadFailed,
                $"固件返回了异常值：{left}/{right} RPM");
        }

        return new FanSensorSnapshot(left, right, FanReadState.Ready);
    }

    public void Dispose()
    {
        _handle?.Dispose();
        _handle = null;
    }

    private bool EnsureModuleLoaded()
    {
        if (_handle is { IsInvalid: false, IsClosed: false })
        {
            return true;
        }

        if (DateTimeOffset.UtcNow < _nextLoadAttempt)
        {
            return false;
        }

        _nextLoadAttempt = DateTimeOffset.UtcNow + RetryInterval;
        _handle?.Dispose();
        _handle = NativeMethods.CreateFile(
            PawnIoDevicePath,
            0xC0000000,
            0x00000003,
            IntPtr.Zero,
            3,
            0x80,
            IntPtr.Zero);
        if (_handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            _lastLoadFailure = FanReadState.DriverUnavailable;
            _lastLoadDetail = new Win32Exception(error).Message;
            _handle.Dispose();
            _handle = null;
            return false;
        }

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ModuleResourceName);
        if (stream is null)
        {
            _lastLoadFailure = FanReadState.ReadFailed;
            _lastLoadDetail = "程序包中缺少 TM2424 风扇模块";
            _handle.Dispose();
            _handle = null;
            return false;
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        // 官方 .bin 已包含签名，驱动会校验签名后加载；开发用的 unrestricted 驱动
        // 也会接受同一份二进制，因此无需再自行拼接模块数据。
        var module = memory.ToArray();
        if (!NativeMethods.DeviceIoControl(
                _handle,
                LoadBinaryIoctl,
                module,
                (uint)module.Length,
                null,
                0,
                out _,
                IntPtr.Zero))
        {
            var error = Marshal.GetLastWin32Error();
            // 内嵌模块的 SHA-256 由构建脚本保证，加载失败通常意味着驱动版本
            // 过旧（无法校验官方签名）或当前固件不被模块支持。
            _lastLoadFailure = FanReadState.ModuleRejected;
            _lastLoadDetail = $"PawnIO 无法加载官方 TM2424 风扇模块（Win32 错误 {error}）。"
                + "请右键更新 PawnIO 驱动后重试。";
            _handle.Dispose();
            _handle = null;
            return false;
        }

        _lastLoadFailure = FanReadState.Ready;
        _lastLoadDetail = null;
        return true;
    }

    private static bool IsSupportedMachine()
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        return string.Equals(
                   bios?.GetValue("SystemManufacturer")?.ToString(),
                   "XIAOMI",
                   StringComparison.OrdinalIgnoreCase)
               && string.Equals(
                   bios?.GetValue("BaseBoardProduct")?.ToString(),
                   "TM2424",
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlausibleRpm(int value) => value is >= 0 and <= 20000;

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFile(
            string fileName,
            uint desiredAccess,
            uint shareMode,
            IntPtr securityAttributes,
            uint creationDisposition,
            uint flagsAndAttributes,
            IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeviceIoControl(
            SafeFileHandle device,
            uint controlCode,
            byte[] input,
            uint inputSize,
            byte[]? output,
            uint outputSize,
            out uint bytesReturned,
            IntPtr overlapped);
    }
}
