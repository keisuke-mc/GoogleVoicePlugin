using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Web;
using NAudio.Wave;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Voice;
using YukkuriMovieMaker.Controls;

namespace GoogleVoicePlugin;

[PluginDetails(AuthorName = "GoogleVoicePlugin")]
public sealed class GoogleVoicePlugin : IVoicePlugin
{
    private static readonly IReadOnlyList<GoogleLanguage> Languages =
    [
        new("ja", "日本語"), new("en", "English"), new("en-US", "English (US)"),
        new("en-GB", "English (UK)"), new("zh-CN", "中文 (简体)"), new("zh-TW", "中文 (繁體)"),
        new("ko", "한국어"), new("es", "Español"), new("fr", "Français"),
        new("de", "Deutsch"), new("it", "Italiano"), new("pt", "Português"),
        new("ru", "Русский"), new("ar", "العربية"), new("hi", "हिन्दी"),
        new("nl", "Nederlands"), new("pl", "Polski"), new("tr", "Türkçe"),
        new("sv", "Svenska"), new("da", "Dansk"), new("fi", "Suomi"),
        new("no", "Norsk"), new("cs", "Čeština"), new("el", "Ελληνικά"),
        new("he", "עברית"), new("id", "Bahasa Indonesia"), new("vi", "Tiếng Việt"),
        new("th", "ไทย"), new("uk", "Українська"), new("ro", "Română")
    ];

    public string Name => "Google音声 (非公式)";
    public IEnumerable<IVoiceSpeaker> Voices => Languages.Select(x => new GoogleVoiceSpeaker(x.Code, x.Name));
    public bool CanUpdateVoices => false;
    public bool IsVoicesCached => true;
    public Task UpdateVoicesAsync() => Task.CompletedTask;
}

internal sealed record GoogleLanguage(string Code, string Name);

public sealed class GoogleVoiceSpeaker : IVoiceSpeaker
{
    private static readonly SemaphoreSlim RequestGate = new(1, 1);
    private readonly GoogleVoiceLicense license = new();

    public GoogleVoiceSpeaker(string code, string name) { ID = code; SpeakerName = name; }
    public string EngineName => "Google翻訳TTS";
    public string SpeakerName { get; }
    public string API => "GoogleTranslateTts";
    public string ID { get; }
    public bool IsVoiceDataCachingRequired => true;
    public SupportedTextFormat Format => SupportedTextFormat.Text;
    public IVoiceLicense License => license;
    public IVoiceResource? Resource => null;
    public string SpeakerAuthor => "Google";
    public string SpeakerContentId => string.Empty;
    public string EngineAuthor => "Google";
    public string EngineContentId => string.Empty;

    public bool IsMatch(string api, string id) => api == API && id == ID;
    public IVoiceParameter CreateVoiceParameter() => new GoogleVoiceParameter();
    public IVoiceParameter MigrateParameter(IVoiceParameter currentParameter) =>
        currentParameter is GoogleVoiceParameter ? currentParameter : CreateVoiceParameter();
    public Task<string> ConvertKanjiToYomiAsync(string text, IVoiceParameter voiceParameter) =>
        throw new NotSupportedException();

    public async Task<IVoicePronounce?> CreateVoiceAsync(
        string text, IVoicePronounce? pronounce, IVoiceParameter? parameter, string filePath)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("読み上げるテキストが空です。", nameof(text));
        var speed = parameter is GoogleVoiceParameter p ? p.Speed : 0;
        await RequestGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var client = new GoogleTtsClient();
            var mp3 = await client.GetSpeechAsync(text, ID).ConfigureAwait(false);
            if (Math.Abs(speed) < 0.001)
            {
                await File.WriteAllBytesAsync(filePath, mp3).ConfigureAwait(false);
            }
            else
            {
                AudioResampler.WriteAtSpeed(mp3, filePath, Math.Pow(2, speed / 10.0));
            }
            return null;
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Google翻訳TTSへの接続に失敗しました。時間をおいて再試行してください。", ex);
        }
        finally { RequestGate.Release(); }
    }
}

internal sealed class GoogleTtsClient
{
    private const int MaxChunkLength = 180;
    private static readonly HttpClient Http = CreateClient();

    public async Task<byte[]> GetSpeechAsync(string text, string language)
    {
        using var output = new MemoryStream();
        foreach (var chunk in SplitText(text))
        {
            var url = "https://translate.google.com/translate_tts?ie=UTF-8&client=tw-ob&tl="
                + Uri.EscapeDataString(language) + "&q=" + Uri.EscapeDataString(chunk);
            using var response = await Http.GetAsync(url).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.Forbidden)
                throw new HttpRequestException("Google翻訳TTSがアクセスを制限しています。", null, response.StatusCode);
            response.EnsureSuccessStatusCode();
            await (await response.Content.ReadAsStreamAsync().ConfigureAwait(false)).CopyToAsync(output).ConfigureAwait(false);
        }
        return output.ToArray();
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Mozilla", "5.0"));
        return client;
    }

    private static IEnumerable<string> SplitText(string text)
    {
        var remaining = text.Trim();
        while (remaining.Length > MaxChunkLength)
        {
            var length = MaxChunkLength;
            for (var i = MaxChunkLength; i > MaxChunkLength / 2; i--)
            {
                if ("。！？、,.!?;；\n".Contains(remaining[i - 1])) { length = i; break; }
            }
            yield return remaining[..length];
            remaining = remaining[length..].TrimStart();
        }
        if (remaining.Length > 0) yield return remaining;
    }
}

internal static class AudioResampler
{
    public static void WriteAtSpeed(byte[] mp3, string filePath, double speed)
    {
        using var input = new Mp3FileReader(new MemoryStream(mp3));
        var format = input.WaveFormat;
        var outputFormat = new WaveFormat(Math.Clamp((int)(format.SampleRate * speed), 8000, 192000), format.BitsPerSample, format.Channels);
        using var output = new WaveFileWriter(filePath, outputFormat);
        var buffer = new byte[format.AverageBytesPerSecond * 2];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, read);
    }
}

internal sealed class GoogleVoiceParameter : VoiceParameterBase
{
    private double speed;

    [Display(Name = "話速", Description = "Google翻訳TTSの再生速度")]
    [TextBoxSlider("F1", "倍", -10, 10, Delay = -1)]
    [Range(-10, 10)]
    [DefaultValue(0)]
    public double Speed { get => speed; set => Set(ref speed, value); }
}

internal sealed class GoogleVoiceLicense : CommonVoiceLicense
{
    public GoogleVoiceLicense() : base(
        "Google翻訳の非公式TTSエンドポイントを利用します。利用規約とサービスの制限を確認してください。",
        VoiceLicenseDisplayLocation.CharacterEditor,
        "https://policies.google.com/terms") { }
}
