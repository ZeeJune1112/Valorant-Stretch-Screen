using System;
using System.Diagnostics;
using System.Threading;

namespace ValorantStretch
{
    internal static class DesktopRestoreWatchdog
    {
        private const string MutexName = @"Local\ValorantStretch.DesktopRestoreWatchdog";
        private const string CancelEventName = @"Local\ValorantStretch.DesktopRestoreWatchdog.Cancel";

        internal static void CancelExisting()
        {
            try
            {
                using (EventWaitHandle cancel = EventWaitHandle.OpenExisting(CancelEventName))
                    cancel.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
            }
            catch
            {
            }
        }

        internal static bool StartHidden()
        {
            try
            {
                ProcessStartInfo start = new ProcessStartInfo();
                start.FileName = System.Windows.Forms.Application.ExecutablePath;
                start.Arguments = "--restore-watchdog";
                start.UseShellExecute = false;
                start.CreateNoWindow = true;
                start.WindowStyle = ProcessWindowStyle.Hidden;
                Process process = Process.Start(start);
                bool started = process != null;
                if (process != null) process.Dispose();
                OperationLog.Append(started
                    ? "Desktop restore watchdog handoff started"
                    : "Desktop restore watchdog handoff did not start");
                return started;
            }
            catch (Exception ex)
            {
                OperationLog.Append("Desktop restore watchdog start failed: " + ex.Message);
                return false;
            }
        }

        internal static int Run()
        {
            bool ownsMutex = false;
            using (Mutex mutex = new Mutex(false, MutexName))
            {
                try
                {
                    try
                    {
                        ownsMutex = mutex.WaitOne(2000, false);
                    }
                    catch (AbandonedMutexException)
                    {
                        ownsMutex = true;
                    }

                    if (!ownsMutex)
                    {
                        OperationLog.Append("Desktop restore watchdog skipped: another watchdog is active");
                        return 0;
                    }

                    using (EventWaitHandle cancel = new EventWaitHandle(false, EventResetMode.ManualReset, CancelEventName))
                    {
                        cancel.Reset();
                        BackupRecord backup = BackupStore.Load();
                        if (backup == null)
                        {
                            OperationLog.Append("Desktop restore watchdog stopped: no display backup");
                            return 0;
                        }

                        OperationLog.Append("Desktop restore watchdog active: target=" + backup.ToMode());
                        DateTime startedAt = DateTime.UtcNow;
                        DateTime gameMissingSince = DateTime.MinValue;
                        DateTime lastRestoreAttempt = DateTime.MinValue;

                        while (true)
                        {
                            if (cancel.WaitOne(0))
                            {
                                OperationLog.Append("Desktop restore watchdog cancelled by foreground app");
                                return 0;
                            }

                            bool gameRunning = SafeIsGameRunning();
                            DateTime now = DateTime.UtcNow;
                            if (gameRunning)
                            {
                                gameMissingSince = DateTime.MinValue;
                            }
                            else if (gameMissingSince == DateTime.MinValue)
                            {
                                gameMissingSince = now;
                            }

                            if ((now - lastRestoreAttempt).TotalMilliseconds >= 900)
                            {
                                string restoreMessage;
                                if (TryRestoreIfNeeded(backup, out restoreMessage))
                                {
                                    if (!string.IsNullOrEmpty(restoreMessage))
                                        OperationLog.Append("Desktop restore watchdog corrected drift: " + restoreMessage);
                                }
                                else
                                {
                                    OperationLog.Append("Desktop restore watchdog retry failed: " + restoreMessage);
                                }
                                lastRestoreAttempt = now;
                            }

                            bool startupGraceElapsed = (now - startedAt).TotalMilliseconds >= 3000;
                            bool gameExitStable = gameMissingSince != DateTime.MinValue &&
                                                  (now - gameMissingSince).TotalMilliseconds >= 3000;
                            if (startupGraceElapsed && gameExitStable)
                            {
                                string finalMessage;
                                TryRestoreIfNeeded(backup, out finalMessage);
                                OperationLog.Append("Desktop restore watchdog finished after game exit" +
                                                    (string.IsNullOrEmpty(finalMessage) ? string.Empty : ": " + finalMessage));
                                return 0;
                            }

                            if (cancel.WaitOne(400))
                            {
                                OperationLog.Append("Desktop restore watchdog cancelled by foreground app");
                                return 0;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    OperationLog.Append("Desktop restore watchdog exception: " + ex.Message);
                    return 1;
                }
                finally
                {
                    if (ownsMutex)
                    {
                        try { mutex.ReleaseMutex(); }
                        catch { }
                    }
                }
            }
        }

        internal static bool MatchesBackup(DisplayMode current, BackupRecord backup)
        {
            return current != null && backup != null &&
                   current.Width == backup.Width &&
                   current.Height == backup.Height &&
                   (backup.Frequency <= 0 || current.Frequency == backup.Frequency);
        }

        private static bool TryRestoreIfNeeded(BackupRecord backup, out string message)
        {
            message = string.Empty;
            string device = backup.DeviceName;
            try
            {
                if (string.IsNullOrEmpty(device)) device = DisplayApi.GetPrimaryDeviceName();
                DisplayMode current = DisplayApi.GetCurrentMode(device);
                if (MatchesBackup(current, backup)) return true;

                string applyMessage;
                bool restored = DisplayApi.ApplyTemporaryMode(device, backup.ToMode(), out applyMessage);
                if (!restored)
                {
                    string primary = DisplayApi.GetPrimaryDeviceName();
                    if (!string.Equals(primary, device, StringComparison.OrdinalIgnoreCase))
                    {
                        device = primary;
                        restored = DisplayApi.ApplyTemporaryMode(device, backup.ToMode(), out applyMessage);
                    }
                }
                if (!restored)
                {
                    message = applyMessage;
                    return false;
                }

                string stableMessage;
                bool stable = DisplayApi.WaitForMode(device, backup.ToMode(), 3500, 450, out stableMessage);
                message = current + " -> " + backup.ToMode() + "; " + stableMessage;
                return stable;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return false;
            }
        }

        private static bool SafeIsGameRunning()
        {
            try { return ValorantConfig.IsShippingGameRunning(); }
            catch { return false; }
        }
    }
}
