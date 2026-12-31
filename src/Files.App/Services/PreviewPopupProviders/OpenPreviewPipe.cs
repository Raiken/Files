// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Microsoft.Win32.SafeHandles;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.Security.Authorization;

namespace Files.App.Services.PreviewPopupProviders
{
	// Open Preview Protocol v1. A pipe name is a discovery hint, never a trust decision.
	internal static class OpenPreviewPipe
	{
		private const string Prefix = "OpenPreview.";
		private static readonly UTF8Encoding Utf8 = new(false, true);

		internal static bool ValidId(string? id) =>
			id is { Length: > 0 and <= 64 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

		internal static string[] Discover()
		{
			try
			{
				using var identity = WindowsIdentity.GetCurrent();
				using var process = Process.GetCurrentProcess();
				if (identity.User is not { } user)
					return [];

				var tail = $".{user.Value}.{process.SessionId}";
				return Directory.EnumerateFiles(@"\\.\pipe\")
					.Select(Path.GetFileName)
					.Where(name => name is not null && name.Length > Prefix.Length + tail.Length &&
						name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) &&
						name.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
					.Select(name => name![Prefix.Length..^tail.Length])
					.Where(ValidId)
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.Order(StringComparer.OrdinalIgnoreCase)
					.ToArray();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
			{
				return [];
			}
		}

		private static bool LocalFile(string path, CancellationToken cancellation)
		{
			if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
				path.AsSpan(2).ContainsAny(":|/<>\"?*") || path.Any(char.IsControl) ||
				!string.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase))
				return false;

			var drive = new DriveInfo(path[..3]);
			if (drive.DriveType is not (System.IO.DriveType.Fixed or System.IO.DriveType.Removable or System.IO.DriveType.Ram))
				return false;

			// A local-looking path can reach a remote destination through a junction.
			for (int i = 3; i < path.Length; i++)
			{
				if (path[i] == '\\' && (cancellation.IsCancellationRequested || File.GetAttributes(path[..i]).HasFlag(FileAttributes.ReparsePoint)))
					return false;
			}

			return (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
		}

		// Called on a worker. Bound the connection and write together, including a busy pipe.
		internal static async Task<bool> SendAsync(string id, string verb, string path, CancellationToken cancellation)
		{
			try
			{
				if (!ValidId(id) || cancellation.IsCancellationRequested)
					return false;

				var line = $"{verb}|{path}";
				if (Utf8.GetByteCount(line) > 32768)
					return false;

				using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
				timeout.CancelAfter(500);
				var requiresFile = verb == "Toggle" || (verb == "Switch" && path.Length != 0);
				if (requiresFile ? !LocalFile(path, timeout.Token) : path.Length != 0)
					return false;

				using var identity = WindowsIdentity.GetCurrent();
				using var process = Process.GetCurrentProcess();
				if (identity.User is not { } user)
					return false;

				var session = process.SessionId;
				using var pipe = new NamedPipeClientStream(".", $"{Prefix}{id}.{user.Value}.{session}",
					PipeDirection.Out, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
				await pipe.ConnectAsync(500, timeout.Token).ConfigureAwait(false);
				if (!Trusted(pipe.SafePipeHandle, user, session) || timeout.IsCancellationRequested)
					return false;

				await pipe.WriteAsync(Utf8.GetBytes(line + "\n"), timeout.Token).ConfigureAwait(false);
				return true;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or
				OperationCanceledException or ArgumentException or System.Security.SecurityException or NotSupportedException)
			{
				return false;
			}
		}

		private static unsafe bool Trusted(SafePipeHandle handle, SecurityIdentifier user, int session)
		{
			if (!PInvoke.GetNamedPipeServerSessionId(handle, out uint serverSession) || serverSession != session)
				return false;

			const OBJECT_SECURITY_INFORMATION flags = OBJECT_SECURITY_INFORMATION.OWNER_SECURITY_INFORMATION | OBJECT_SECURITY_INFORMATION.LABEL_SECURITY_INFORMATION;
			if (PInvoke.GetSecurityInfo(handle, SE_OBJECT_TYPE.SE_KERNEL_OBJECT, flags,
				out var owner, out _, out _, out var labels, out var descriptor) != WIN32_ERROR.ERROR_SUCCESS)
				return false;

			try
			{
				if (owner.Value == null || new SecurityIdentifier((nint)owner.Value) != user)
					return false;

				// Windows treats an object without a mandatory label as medium integrity.
				if (labels == null)
					return true;

				for (uint i = 0; i < labels->AceCount; i++)
				{
					void* raw;
					if (!PInvoke.GetAce(labels, i, &raw))
						return false;
					var ace = (SYSTEM_MANDATORY_LABEL_ACE*)raw;
					if (ace->Header.AceType != 0x11) // SYSTEM_MANDATORY_LABEL_ACE_TYPE
						continue;

					var sid = new SecurityIdentifier((nint)(&ace->SidStart)).Value;
					if (!sid.StartsWith("S-1-16-", StringComparison.Ordinal) ||
						!uint.TryParse(sid.AsSpan(7), out uint level) || level < 0x2000)
						return false;
				}

				return true;
			}
			finally
			{
				PInvoke.LocalFree(new HLOCAL(descriptor.Value));
			}
		}
	}
}
