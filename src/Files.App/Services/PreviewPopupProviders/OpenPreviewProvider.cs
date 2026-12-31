// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Microsoft.UI.Xaml;

namespace Files.App.Services.PreviewPopupProviders
{
	internal sealed class OpenPreviewProvider(string id) : IPreviewPopupProvider
	{
		private readonly CancellationTokenSource retired = new();
		private readonly SemaphoreSlim sender = new(1, 1);
		private readonly IContentPageContext context = Ioc.Default.GetRequiredService<IContentPageContext>();
		private CancellationTokenSource? pendingSwitch;
		private (IShellPage? Page, string? Folder)? source;
		private string? previewPath;

		private (IShellPage? Page, string? Folder) CurrentSource => (context.ShellPage, context.Folder?.ItemPath);

		internal string Id { get; } = id;

		internal void Retire()
		{
			retired.Cancel();
			StopFollowing();
		}

		public bool SupportsHoldToPreview => true;

		public Task<bool> DetectAvailability() => Task.Run(() => OpenPreviewPipe.SendAsync(Id, "Switch", string.Empty, retired.Token));

		public Task TogglePreviewPopupAsync(string path) => SendAsync("Toggle", path);

		// Files reports selections even when closed and before a tab change finishes.
		public Task SwitchPreviewAsync(string path) =>
			source is not null && source == CurrentSource ? SendAsync("Switch", path) : Task.CompletedTask;

		public Task ClosePreviewAsync() => SendAsync("Close", string.Empty);

		private void StartFollowing()
		{
			source = CurrentSource;
			context.PropertyChanged += OnContextChanged;
			MainWindow.Instance.Activated += OnActivated;
		}

		private void StopFollowing()
		{
			if (source is null)
				return;

			context.PropertyChanged -= OnContextChanged;
			MainWindow.Instance.Activated -= OnActivated;
			source = null;
			previewPath = null;
			pendingSwitch?.Cancel();
		}

		private void OnContextChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (source != CurrentSource)
				StopFollowing();
			else if (e.PropertyName == nameof(context.SelectedItems) && context.SelectedItem is null)
				pendingSwitch?.Cancel();
		}

		private void OnActivated(object sender, WindowActivatedEventArgs e)
		{
			if (e.WindowActivationState == WindowActivationState.Deactivated)
				StopFollowing();
		}

		private async Task SendAsync(string verb, string path)
		{
			// A newer selection supersedes a pending switch, never an explicit toggle.
			using var update = verb == "Switch" ? CancellationTokenSource.CreateLinkedTokenSource(retired.Token) : null;
			if (verb != "Toggle")
			{
				pendingSwitch?.Cancel();
				pendingSwitch = update;
			}

			await sender.WaitAsync();
			try
			{
				var token = update?.Token ?? retired.Token;
				if (token.IsCancellationRequested || (verb != "Toggle" && source != CurrentSource))
					return;

				if (source is null)
					StartFollowing();

				var same = string.Equals(previewPath, path, StringComparison.OrdinalIgnoreCase);
				if (verb == "Switch" && same)
					return;

				var sent = await Task.Run(() => OpenPreviewPipe.SendAsync(Id, verb, path, token));
				if (verb == "Close" || (verb == "Toggle" && (!sent || same)))
					StopFollowing();
				else if (sent && source is not null)
					previewPath = path;
			}
			finally
			{
				if (pendingSwitch == update)
					pendingSwitch = null;
				sender.Release();
			}
		}
	}
}
