namespace Hakobu.Services;

// "Send feedback" (Settings › About; feature-ideas.md item 20), from Atelas' Feedback: opens the mail app to the support
// address with a short template, the crash report attached only when the player chooses. Hakobu sends nothing itself.
// Without a mail app the caller shows the address in the Sheet (SheetPages.FeedbackPage), never a system alert.
public static class Feedback {
    public const string Address = "hakobu@supudo.net";

    public static bool CanCompose {
        get {
            try {
                return Email.Default.IsComposeSupported;
            } catch {
                return false;
            }
        }
    }

    // False when there is no mail app (or it could not be opened).
    public static async Task<bool> ComposeAsync(bool attachCrashReport) {
        if (!CanCompose) {
            return false;
        }
        // "Hakobu feedback (1.0, Android 14)"
        string subject = string.Format(AppLanguages.Feedback_SubjectFormat, AppInfo.Current.VersionString, $"{DeviceInfo.Current.Platform} {DeviceInfo.Current.VersionString}");
        string body = string.Format(AppLanguages.Feedback_BodyFormat, CrashLogger.DeviceLine());
        string? report = attachCrashReport ? CrashLogger.CopyForSending() : null;
        try {
            // A short trip out of the app: the app icon is not switched under it (Services/AppIcons).
            AppIcons.ShortTrip();
#if ANDROID
            ComposeAndroid(subject, body, report);
            await Task.CompletedTask;
#else
            var message = new EmailMessage { To = [Address], Subject = subject, Body = body };
            if (report != null) {
                message.Attachments = [new EmailAttachment(report)];
            }
            await Email.Default.ComposeAsync(message);
#endif
            return true;
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Mail app not opened: {e.Message}");
            return false;
        }
    }

#if ANDROID
    // With an attachment, Essentials sends a plain ACTION_SEND, which offers every app that takes a file (Drive,
    // Bluetooth, …). The mail apps are found through mailto (a selector intent is refused on Samsung), and the
    // message goes only to them; with several, the system chooser lists just those. The report goes through
    // Essentials' file provider (the copy is in the cache folder, which it serves).
    private static void ComposeAndroid(string subject, string body, string? report) {
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        var probe = new Android.Content.Intent(Android.Content.Intent.ActionSendto, Android.Net.Uri.Parse("mailto:"));
        var apps = context.PackageManager!.QueryIntentActivities(probe, Android.Content.PM.PackageInfoFlags.MatchDefaultOnly)
            .Select(r => r.ActivityInfo?.PackageName)
            .OfType<string>()
            .Distinct()
            .ToList();
        if (apps.Count == 0) {
            throw new InvalidOperationException("No mail app");
        }
        Android.Net.Uri? uri = report == null ? null
            : AndroidX.Core.Content.FileProvider.GetUriForFile(context, context.PackageName + ".fileProvider", new Java.IO.File(report));
        Android.Content.Intent Message(string package) {
            var send = new Android.Content.Intent(uri == null ? Android.Content.Intent.ActionSendto : Android.Content.Intent.ActionSend);
            if (uri == null) {
                send.SetData(Android.Net.Uri.Parse("mailto:"));
            } else {
                send.SetType("text/plain");
                send.PutExtra(Android.Content.Intent.ExtraStream, uri);
                send.AddFlags(Android.Content.ActivityFlags.GrantReadUriPermission);
            }
            send.PutExtra(Android.Content.Intent.ExtraEmail, new[] { Address });
            send.PutExtra(Android.Content.Intent.ExtraSubject, subject);
            send.PutExtra(Android.Content.Intent.ExtraText, body);
            send.SetPackage(package);
            return send;
        }
        var start = Message(apps[0]);
        if (apps.Count > 1) {
            start = Android.Content.Intent.CreateChooser(start, (string?)null)!;
            start.PutExtra(Android.Content.Intent.ExtraInitialIntents, apps.Skip(1).Select(p => (Android.OS.IParcelable)Message(p)).ToArray());
        }
        if (Platform.CurrentActivity == null) {
            start.AddFlags(Android.Content.ActivityFlags.NewTask);
        }
        context.StartActivity(start);
    }
#endif
}
