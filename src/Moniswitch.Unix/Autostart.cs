// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Security;
using System.Text;

namespace Moniswitch.Unix;

/// <summary>The files that make a desktop open Moniswitch at login.</summary>
public static class Autostart
{
    public const string BackgroundArgument = "--background";

    public static string LinuxPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "moniswitch.desktop");

    public static string MacPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", "com.galactrex.moniswitch.plist");

    internal static string DesktopEntry(string program)
    {
        // The desktop entry format unescapes twice: once as text, once as a quoted word.
        var quoted = new StringBuilder();
        foreach (var letter in program)
        {
            quoted.Append(letter switch
            {
                '\\' => @"\\\\",
                '"' or '`' or '$' => $@"\\{letter}",
                '%' => "%%",
                _ => letter.ToString()
            });
        }

        return "[Desktop Entry]\n" +
               "Type=Application\n" +
               "Name=Moniswitch\n" +
               $"Exec=\"{quoted}\" {BackgroundArgument}\n" +
               "X-GNOME-Autostart-enabled=true\n";
    }

    internal static string LaunchAgent(string program) =>
        $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key><string>com.galactrex.moniswitch</string>
          <key>ProgramArguments</key>
          <array>
            <string>{SecurityElement.Escape(program)}</string>
            <string>{BackgroundArgument}</string>
          </array>
          <key>RunAtLoad</key><true/>
          <key>ProcessType</key><string>Interactive</string>
        </dict>
        </plist>

        """.ReplaceLineEndings("\n");
}
