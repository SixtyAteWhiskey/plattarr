namespace NzbDrone.Core.Notifications.Webhook
{
    public class WebhookHygienePayload : WebhookPayload
    {
        public HygieneNotificationMessage Hygiene { get; set; }
    }
}
