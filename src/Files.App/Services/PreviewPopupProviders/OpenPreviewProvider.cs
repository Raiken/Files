// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

namespace Files.App.Services.PreviewPopupProviders
{
	internal sealed class OpenPreviewProvider(string id) : IPreviewPopupProvider
	{
		private readonly CancellationTokenSource retired = new();
		private readonly SemaphoreSlim sender = new(1, 1);
		private bool toggleSent;

		internal string Id { get; } = id;

		internal void Retire() => retired.Cancel();

		public bool SupportsHoldToPreview => true;

		public Task<bool> DetectAvailability() => Task.Run(() => OpenPreviewPipe.SendAsync(Id, "Switch", string.Empty, retired.Token));

		public Task TogglePreviewPopupAsync(string path) => SendAsync("Toggle", path);

		// Selection changes also arrive while the popup is closed. Only share an explicitly requested file.
		public Task SwitchPreviewAsync(string path) => Task.CompletedTask;

		public Task ClosePreviewAsync() => SendAsync("Close", string.Empty);

		private async Task SendAsync(string verb, string path)
		{
			await sender.WaitAsync();
			try
			{
				if (retired.IsCancellationRequested || (verb == "Close" && !toggleSent))
					return;

				var sent = await Task.Run(() => OpenPreviewPipe.SendAsync(Id, verb, path, retired.Token));
				toggleSent = verb == "Toggle" && sent;
			}
			finally
			{
				sender.Release();
			}
		}
	}
}
