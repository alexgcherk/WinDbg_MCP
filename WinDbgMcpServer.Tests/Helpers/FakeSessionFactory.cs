// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using WinDbgMcpServer.Debugger;

namespace WinDbgMcpServer.Tests.Helpers;

/// <summary>
/// Creates lightweight <see cref="CdbSession"/> instances that have no underlying
/// process, suitable for testing components that depend on the session object
/// (e.g., <see cref="SessionRegistry"/>) without starting a real debugger.
/// </summary>
public static class FakeSessionFactory
{
    public static CdbSession BuildFakeSession()
    {
        // dumpPath need not exist; Path.GetFullPath() is called in the constructor
        // but the file is only checked in StartAsync(), which we do not call here.
        var dumpPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dmp");

        return new CdbSession(
            cdbPath: "fake-cdb.exe",
            dumpPath: dumpPath,
            symbolPath: "fake-sym",
            imagePath: null,
            maxCapturedLinesPerCommand: 100);
    }
}
