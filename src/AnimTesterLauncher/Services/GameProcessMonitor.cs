using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AnimTesterLauncher.Services;

internal static class GameProcessMonitor
{
    private const int SwRestore = 9;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ShowWindow(IntPtr windowHandle, int command);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(IntPtr windowHandle);

    public static string GetStatusText(out bool isRunning)
    {
        foreach (Process process in Process.GetProcessesByName("sm64coopdx"))
        {
            try
            {
                if (process.HasExited)
                {
                    continue;
                }

                isRunning = true;
                string title = string.IsNullOrWhiteSpace(process.MainWindowTitle)
                    ? "janela principal ainda não disponível"
                    : process.MainWindowTitle;
                return $"SM64CoopDX em execução — PID {process.Id} — {title}";
            }
            catch (InvalidOperationException)
            {
                // The process may exit while being inspected.
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Process details may be unavailable for a short time.
            }
            finally
            {
                process.Dispose();
            }
        }

        isRunning = false;
        return "SM64CoopDX não está em execução.";
    }

    public static bool TryFocus(out string message)
    {
        foreach (Process process in Process.GetProcessesByName("sm64coopdx"))
        {
            try
            {
                if (process.HasExited)
                {
                    continue;
                }

                IntPtr windowHandle = process.MainWindowHandle;
                if (windowHandle == IntPtr.Zero)
                {
                    message = "O processo foi encontrado, mas ainda não possui uma janela principal focável.";
                    return false;
                }

                ShowWindow(windowHandle, SwRestore);
                if (SetForegroundWindow(windowHandle))
                {
                    message = $"Janela do SM64CoopDX focada (PID {process.Id}).";
                    return true;
                }

                message = "O Windows não permitiu trazer o SM64CoopDX para frente. Alterne para o jogo manualmente.";
                return false;
            }
            catch (InvalidOperationException)
            {
                // The process may exit between enumeration and focus.
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Process details may be unavailable.
            }
            finally
            {
                process.Dispose();
            }
        }

        message = "Nenhum processo sm64coopdx.exe está em execução.";
        return false;
    }
}
