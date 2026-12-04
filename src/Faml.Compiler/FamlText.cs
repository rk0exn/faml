// Self-contained (no implicit usings, nullable annotations on): also compiled into the Visual Studio extension and the
// QuickLook plugin.
#nullable enable
using System;
using System.Globalization;

/// <summary>
/// FAML's messages are written in Japanese and English: <c>L("日本語", "English")</c>. Japanese is the preferred language:
/// English is used when the UI language is English, Japanese otherwise. FAML_LANGUAGE (ja or en) overrides the UI
/// language; the build passes its choice (MSBuild property FamlLanguage) to the tools with --language, and to the
/// source generator as a compiler-visible property (a thread-scoped choice, see <see cref="Use"/>).
/// Shared by the compiler, the source generator, x2fmigrate, the Visual Studio extension and the QuickLook plugin.
/// </summary>
static class FamlText
{
#if FAML_GENERATOR
    // Analyzers must not read the environment (RS1035): the generator always sets the build's language (Use).
    static readonly bool Default = false;
#else
    static readonly bool Default = Parse(Environment.GetEnvironmentVariable("FAML_LANGUAGE")) ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en";
#endif
    static bool? processChoice;
    [ThreadStatic] static bool? threadChoice;

    /// <summary>True for English, false for Japanese.</summary>
    public static bool English => threadChoice ?? processChoice ?? Default;

    /// <summary>The language name of <see cref="English"/>: "en" or "ja".</summary>
    public static string Language => English ? "en" : "ja";

    /// <summary>The message in the current language.</summary>
    public static string L(string ja, string en) => English ? en : ja;

    /// <summary>"en" is English, "ja" Japanese (case-insensitive); anything else is no choice (null).</summary>
    public static bool? Parse(string? language) => language?.Trim().ToLowerInvariant() switch { "en" => true, "ja" => false, _ => null };

    /// <summary>Chooses the language of this process (--language); an unknown value keeps the current choice.</summary>
    public static void Set(string? language) => processChoice = Parse(language) ?? processChoice;

    /// <summary>Chooses the language of the current thread until the returned scope is disposed.</summary>
    public static Scope Use(string? language)
    {
        var scope = new Scope(threadChoice);
        threadChoice = Parse(language) ?? threadChoice;
        return scope;
    }

#if !FAML_GENERATOR
    /// <summary>
    /// Redirected standard output and error (the build's Exec, pipes) are written as UTF-8 (without BOM), so Japanese
    /// messages reach MSBuild, which reads them as UTF-8, intact. A console keeps its own encoding.
    /// </summary>
    public static void Utf8WhenRedirected()
    {
        var utf8 = new System.Text.UTF8Encoding(false);
        if (Console.IsOutputRedirected) Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
        if (Console.IsErrorRedirected) Console.SetError(new System.IO.StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
    }
#endif

    public readonly struct Scope : IDisposable
    {
        readonly bool? previous;
        internal Scope(bool? previous) { this.previous = previous; }
        public void Dispose() => threadChoice = previous;
    }
}
