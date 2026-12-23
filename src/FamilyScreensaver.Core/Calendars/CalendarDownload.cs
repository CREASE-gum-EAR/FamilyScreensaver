using System.Net;

namespace FamilyScreensaver.Core.Calendars;

/// <summary>A calendar couldn't be fetched. The message is for the user and never contains the link.</summary>
public sealed class CalendarException(string message) : Exception(message);

/// <summary>
/// Fetches a calendar's text from its link. This is the only code in the screensaver that goes online, and
/// only to the links the user added. Links are secret (anyone with one can read the calendar), so they're
/// never put in messages or the log.
/// </summary>
public static class CalendarDownload
{
    private const int MaxBytes = 20 * 1024 * 1024;

    private static readonly Lazy<HttpClient> Client = new(() =>
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxBytes };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CalendarReader/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/calendar, */*;q=0.5");
        return client;
    });

    /// <summary>What a link points to: a web address (webcal:// means https://) or a file's full path.</summary>
    /// <exception cref="CalendarException">It's neither.</exception>
    public static (Uri? Web, string? File) Resolve(string link)
    {
        link = link.Trim().Trim('"');
        if (link.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
            link = "https://" + link["webcal://".Length..];
        if (Path.IsPathFullyQualified(link))
            return (null, link);
        if (Uri.TryCreate(link, UriKind.Absolute, out Uri? uri))
        {
            if (uri.IsFile)
                return (null, uri.LocalPath);
            if (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                return (uri, null);
        }
        throw new CalendarException("That isn't a calendar link. It should start with https:// or webcal://, or be the full path of an .ics file.");
    }

    /// <exception cref="CalendarException">It couldn't be fetched.</exception>
    public static async Task<string> GetAsync(string link, CancellationToken cancellationToken)
    {
        (Uri? web, string? file) = Resolve(link);
        try
        {
            if (file is not null)
            {
                if (!File.Exists(file))
                    throw new CalendarException("The calendar file wasn't found.");
                if (new FileInfo(file).Length > MaxBytes)
                    throw new CalendarException("The calendar file is too big.");
                return await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
            }
            return await Client.Value.GetStringAsync(web, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new CalendarException(ex.StatusCode switch
            {
                HttpStatusCode.NotFound or HttpStatusCode.Gone => "The link doesn't lead to a calendar any more. Copy it again from your calendar's settings.",
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "The calendar isn't shared with this link. Use its private (secret) iCal address.",
                { } status => $"The calendar's website answered with an error ({(int)status}).",
                null => "The calendar's website couldn't be reached.",
            });
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CalendarException("The calendar's website took too long to answer.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CalendarException("The calendar file couldn't be read.");
        }
    }
}
