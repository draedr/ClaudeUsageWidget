using System.Text.Json;

namespace ClaudeUsageWidget;

/// <summary>
/// Models the subset of ~/.claude/.credentials.json we care about.
/// The file may contain other sections (e.g. mcpOAuth); we preserve them on write.
/// </summary>
public sealed class CredentialsFile
{
    public Dictionary<string, JsonElement>? Raw { get; }
    public ClaudeAiOauth? ClaudeAiOauth { get; }

    public CredentialsFile(Dictionary<string, JsonElement>? raw, ClaudeAiOauth? oauth)
    {
        Raw = raw;
        ClaudeAiOauth = oauth;
    }
}

public sealed class ClaudeAiOauth
{
    public string AccessToken { get; init; } = "";
    public string RefreshToken { get; init; } = "";
    public long ExpiresAtMs { get; init; }
    public long RefreshTokenExpiresAtMs { get; init; }
    public string OrganizationUuid { get; init; } = "";
    public string SubscriptionType { get; init; } = "";
}

public static class CredentialsStore
{
    private static string CredentialsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json");

    private static readonly JsonSerializerOptions DocOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static CredentialsFile Load()
    {
        if (!File.Exists(CredentialsPath))
        {
            throw new InvalidOperationException(
                $"Credentials file not found: {CredentialsPath}. Run 'claude' and log in first.");
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(CredentialsPath));
        var raw = new Dictionary<string, JsonElement>();
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            raw[prop.Name] = prop.Value.Clone();
        }

        ClaudeAiOauth? oauth = null;
        if (raw.TryGetValue("claudeAiOauth", out var node) && node.ValueKind == JsonValueKind.Object)
        {
            long GetLong(string name)
            {
                if (node.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number)
                {
                    return (long)v.GetDouble();
                }
                return 0;
            }

            string GetString(string name)
            {
                if (node.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    return v.GetString() ?? "";
                }
                return "";
            }

            oauth = new ClaudeAiOauth
            {
                AccessToken = GetString("accessToken"),
                RefreshToken = GetString("refreshToken"),
                ExpiresAtMs = GetLong("expiresAt"),
                RefreshTokenExpiresAtMs = GetLong("refreshTokenExpiresAt"),
                OrganizationUuid = GetString("organizationUuid"),
                SubscriptionType = GetString("subscriptionType")
            };
        }

        if (oauth is null || string.IsNullOrEmpty(oauth.AccessToken))
        {
            throw new InvalidOperationException(
                "claudeAiOauth section missing or empty in credentials file. Run 'claude' and log in first.");
        }

        return new CredentialsFile(raw, oauth);
    }

    /// <summary>
    /// Atomically replaces only the claudeAiOauth section, preserving every other section
    /// of the credentials file. Safe against concurrent Claude Code writes to the extent
    /// the OS allows: write temp + File.Replace, both within the same directory.
    /// </summary>
    public static void SaveClaudeAiOauth(CredentialsFile original, ClaudeAiOauth updated)
    {
        var root = new Dictionary<string, JsonElement>(original.Raw ?? new Dictionary<string, JsonElement>());
        root["claudeAiOauth"] = JsonSerializer.SerializeToElement(updated, DocOptions);
        var json = JsonSerializer.Serialize(root, DocOptions);

        var dir = Path.GetDirectoryName(CredentialsPath)!;
        var temp = Path.Combine(dir, $".credentials.tmp-{Environment.TickCount64}");
        var backup = temp + ".bak";
        try
        {
            File.WriteAllText(temp, json);
            if (File.Exists(CredentialsPath))
            {
                File.Replace(temp, CredentialsPath, backup);
                TryDelete(backup);
            }
            else
            {
                File.Move(temp, CredentialsPath);
            }
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* best effort */ }
    }
}
