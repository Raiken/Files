// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

namespace Files.App.Services.PreviewPopupProviders
{
	/// <inheritdoc cref="IPreviewPopupService"/>
	internal sealed partial class PreviewPopupService : ObservableObject, IPreviewPopupService
	{
		private readonly IGeneralSettingsService settings;
		private OpenPreviewProvider? selected;
		private int revision;

		public PreviewPopupService(IGeneralSettingsService settings)
		{
			this.settings = settings;
			settings.PropertyChanged += (_, e) =>
			{
				if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(IGeneralSettingsService.OpenPreviewProviderId))
				{
					Interlocked.Increment(ref revision);
					Interlocked.Exchange(ref selected, null)?.Retire();
				}
			};
		}

		public async Task<IPreviewPopupProvider?> GetProviderAsync()
		{
			var version = Volatile.Read(ref revision);
			var id = settings.OpenPreviewProviderId;
			if (!string.IsNullOrEmpty(id))
			{
				// Never fall through to a different previewer when the chosen one is offline.
				if (!OpenPreviewPipe.ValidId(id))
					return null;

				if (selected?.Id != id)
				{
					selected?.Retire();
					selected = new OpenPreviewProvider(id);
				}

				return selected;
			}

			var provider = await DetectDefaultAsync();
			return version == Volatile.Read(ref revision) && string.IsNullOrEmpty(settings.OpenPreviewProviderId) ? provider : null;
		}

		private static async Task<IPreviewPopupProvider?> DetectDefaultAsync()
		{
			if (await QuickLookProvider.Instance.DetectAvailability())
				return QuickLookProvider.Instance;
			if (await SeerProProvider.Instance.DetectAvailability())
				return SeerProProvider.Instance;
			if (await PowerToysPeekProvider.Instance.DetectAvailability())
				return PowerToysPeekProvider.Instance;

			return null;
		}
	}
}
