// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Moniswitch.Core.Tests;
using Moniswitch.Unix.Tests;

if (args is ["--pretend-helper", ..])
{
    return CaptureTests.PretendHelper(args[1..]);
}

return await Checks.RunAsync([.. ToolTests.All, .. ServiceTests.All, .. SystemTests.All, .. SendingTests.All, .. CaptureTests.All]);
