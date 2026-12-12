using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace CpuPowerTempOverlay;

internal sealed record DriverInstallResult(bool Succeeded, bool RestartRequired, string Message);

internal static class PawnIoDriverInstaller
{
    private const string ResourceName = "CpuPowerTempOverlay.Resources.PawnIO_setup.exe";
    private const string ExpectedSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";

    public static async Task<DriverInstallResult> InstallAsync(CancellationToken cancellationToken = default)
    {
        var installerPath = Path.Combine(Path.GetTempPath(), $"PawnIO_setup_2.2.0_{Guid.NewGuid():N}.exe");
        try
        {
            await using var resourceStream = typeof(PawnIoDriverInstaller).Assembly.GetManifestResourceStream(ResourceName);
            if (resourceStream is null)
            {
                return new DriverInstallResult(false, false, "发布包中缺少 PawnIO 安装器，请重新运行 build.ps1。");
            }

            await using (var installerFile = new FileStream(
                             installerPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             81920,
                             FileOptions.Asynchronous))
            {
                await resourceStream.CopyToAsync(installerFile, cancellationToken);
            }

            await using (var installerFile = File.OpenRead(installerPath))
            {
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(installerFile, cancellationToken));
                if (!actualHash.Equals(ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new DriverInstallResult(false, false, "PawnIO 安装器完整性校验失败，已停止安装。");
                }
            }

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = "-install",
                UseShellExecute = true,
            });
            if (process is null)
            {
                return new DriverInstallResult(false, false, "无法启动 PawnIO 安装器。");
            }

            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode switch
            {
                0 => new DriverInstallResult(true, false, "PawnIO 驱动安装完成。"),
                3010 => new DriverInstallResult(true, true, "PawnIO 驱动安装完成，需要重启 Windows。"),
                1223 => new DriverInstallResult(false, false, "已取消 PawnIO 驱动安装。"),
                _ => new DriverInstallResult(false, false, $"PawnIO 安装失败，退出码：{process.ExitCode}。"),
            };
        }
        catch (OperationCanceledException)
        {
            return new DriverInstallResult(false, false, "已取消 PawnIO 驱动安装。");
        }
        catch (Exception exception)
        {
            return new DriverInstallResult(false, false, $"PawnIO 安装失败：{exception.Message}");
        }
        finally
        {
            try
            {
                File.Delete(installerPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
