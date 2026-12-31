// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

namespace Files.App.ViewModels.Settings
{
	public sealed partial class GeneralViewModel
	{
		private List<string> providerIds = [];
		private bool refreshingProviders;

		public List<string> PreviewProviders { get; private set; } = [];

		public int PreviewProviderIndex
		{
			get
			{
				var chosen = UserSettingsService.GeneralSettingsService.OpenPreviewProviderId;
				return providerIds.FindIndex(id => string.Equals(id, chosen, StringComparison.OrdinalIgnoreCase));
			}
			set
			{
				if (!refreshingProviders && value >= 0 && value < providerIds.Count && value != PreviewProviderIndex)
					UserSettingsService.GeneralSettingsService.OpenPreviewProviderId = providerIds[value];
			}
		}

		private int refreshVersion;

		internal async Task LoadPreviewProvidersAsync()
		{
			var version = ++refreshVersion;
			var running = await Task.Run(OpenPreviewPipe.Discover);
			if (version != refreshVersion)
				return;

			var chosen = UserSettingsService.GeneralSettingsService.OpenPreviewProviderId;
			refreshingProviders = true;
			try
			{
				var previous = PreviewProviders;
				providerIds = [string.Empty, .. running];
				PreviewProviders = [Strings.Default.GetLocalizedResource(), .. running.Select(id => $"Open Preview · {id}")];
				if (OpenPreviewPipe.ValidId(chosen) && !running.Contains(chosen, StringComparer.OrdinalIgnoreCase))
				{
					providerIds.Add(chosen);
					PreviewProviders.Add(string.Format(Strings.PreviewPopupOffline.GetLocalizedResource(), chosen));
				}

				if (!PreviewProviders.SequenceEqual(previous))
					OnPropertyChanged(nameof(PreviewProviders));
				OnPropertyChanged(nameof(PreviewProviderIndex));
			}
			finally
			{
				refreshingProviders = false;
			}
		}
	}
}
