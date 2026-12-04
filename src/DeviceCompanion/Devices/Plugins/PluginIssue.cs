// SPDX-License-Identifier: AGPL-3.0-only
namespace DeviceCompanion
{
    // A user descriptor that could not be accepted. Only the base file name and
    // a reason code are retained; the file's content never reaches the shell.
    internal sealed record PluginIssue(string FileName, string ReasonCode);
}
