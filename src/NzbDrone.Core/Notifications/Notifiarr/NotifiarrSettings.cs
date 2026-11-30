using System.Globalization;
using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.Notifications.Notifiarr
{
    public class NotifiarrSettingsValidator : AbstractValidator<NotifiarrSettings>
    {
        public NotifiarrSettingsValidator()
        {
            RuleFor(c => c.APIKey).NotEmpty();
            RuleFor(c => c.HygieneChannelId).Must(value => string.IsNullOrWhiteSpace(value) || NotifiarrSettings.ValidChannel(value))
                .WithMessage("Enter the numeric Discord channel ID for Hygiene notifications.");
        }
    }

    public class NotifiarrSettings : NotificationSettingsBase<NotifiarrSettings>
    {
        private static readonly NotifiarrSettingsValidator Validator = new();

        [FieldDefinition(0, Label = "ApiKey", Privacy = PrivacyLevel.ApiKey, HelpText = "NotificationsNotifiarrSettingsApiKeyHelpText", HelpLink = "https://notifiarr.com")]
        public string APIKey { get; set; }

        [FieldDefinition(1, Label = "Hygiene Discord channel ID", HelpText = "Required for Hygiene events. Enable Notifiarr's Passthrough integration and enter the destination channel ID. Regular media events use the Radarr integration.", HelpLink = "https://notifiarr.wiki/pages/integrations/passthrough/")]
        public string HygieneChannelId { get; set; }

        public static bool ValidChannel(string value) => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var channel) && channel > 0;

        public override NzbDroneValidationResult Validate()
        {
            return new NzbDroneValidationResult(Validator.Validate(this));
        }
    }
}
