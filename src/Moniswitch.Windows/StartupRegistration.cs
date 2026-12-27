// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.Win32;
using System.Security;

namespace Moniswitch.Windows;

public static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Moniswitch";
    public const string BackgroundArgument = "--background";

    public static void Apply(bool enabled)
    {
        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath) ||
            !string.Equals(Path.GetFileName(executablePath), "Moniswitch.exe", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
            {
                key.SetValue(ValueName, BuildCommand(executablePath), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or SecurityException or IOException)
        {
            // Startup registration is a convenience. A policy-managed registry
            // must not prevent display routing from starting.
        }
    }

    /// <summary>Windows starts it in the tray, not with a window nobody asked for.</summary>
    internal static string BuildCommand(string executablePath) => $"\"{executablePath}\" {BackgroundArgument}";
}
