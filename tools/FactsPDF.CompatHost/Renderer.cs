using System.Text.Json.Serialization;

namespace FactsPDF.CompatHost;

internal sealed record Family(string Name, string Regular, string Bold, string Italic, string BoldItalic);

internal sealed record HostEnvironment(Family[] Families, Dictionary<string, string> Generics, string DefaultFamily);

internal sealed record HostResource(string Kind, string Name, string Path);

internal sealed record HostRequest(string Id, string Html, HostResource[]? Resources = null);

internal sealed record HostResponse(
    string Id,
    string? Pdf = null,
    string? Code = null,
    string? Message = null,
    string? Crash = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HostEnvironment))]
[JsonSerializable(typeof(HostRequest))]
[JsonSerializable(typeof(HostResponse))]
internal sealed partial class HostJsonContext : JsonSerializerContext;

internal sealed class Renderer
{
    private readonly PdfWriter baseWriter;

    public Renderer(HostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var families = environment.Families ?? [];
        var generics = environment.Generics;
        var writer = Pdf.Write().WithTaggedPdf(false).WithStrict(false);
        if (families.Length > 0 || (generics is { Count: > 0 }) || !string.IsNullOrWhiteSpace(environment.DefaultFamily))
        {
            var loaded = new Dictionary<string, PdfFont>(StringComparer.Ordinal);
            PdfFont LoadFont(string path)
            {
                var full = Path.GetFullPath(path);
                if (!loaded.TryGetValue(full, out var font))
                {
                    font = PdfFont.FromFile(full);
                    loaded[full] = font;
                }

                return font;
            }

            writer = writer.WithFonts(setup =>
            {
                var byFamily = new Dictionary<string, (PdfFont Regular, PdfFont Bold, PdfFont Italic, PdfFont BoldItalic)>(
                    StringComparer.OrdinalIgnoreCase);

                foreach (var family in families)
                {
                    var regular = LoadFont(family.Regular);
                    var bold = LoadFont(family.Bold);
                    var italic = LoadFont(family.Italic);
                    var boldItalic = LoadFont(family.BoldItalic);
                    setup.Family(family.Name, regular, bold, italic, boldItalic);
                    byFamily[family.Name.Trim()] = (regular, bold, italic, boldItalic);
                }

                if (generics is not null)
                {
                    foreach (var generic in generics)
                    {
                        setup.Generic(generic.Key, generic.Value);
                    }
                }

                if (!string.IsNullOrWhiteSpace(environment.DefaultFamily))
                {
                    var defaultName = environment.DefaultFamily.Trim();
                    if (!byFamily.TryGetValue(defaultName, out var fallback))
                    {
                        throw new ArgumentException(
                            $"Default family '{environment.DefaultFamily}' is not declared.",
                            nameof(environment));
                    }

                    setup.Regular(fallback.Regular)
                        .Bold(fallback.Bold)
                        .Italic(fallback.Italic)
                        .BoldItalic(fallback.BoldItalic);
                }
            });
        }

        baseWriter = writer;
    }

    public HostResponse Render(HostRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var writer = baseWriter;
            if (request.Resources is { Length: > 0 } resources)
            {
                foreach (var resource in resources)
                {
                    writer = resource.Kind switch
                    {
                        "image" => writer.WithImage(resource.Name, PdfImage.FromFile(resource.Path)),
                        "stylesheet" => writer.WithStylesheet(resource.Name, File.ReadAllText(resource.Path)),
                        "font" => writer.WithFontResource(resource.Name, PdfFont.FromFile(resource.Path)),
                        _ => throw new ArgumentException($"Unknown resource kind '{resource.Kind}'.", nameof(request)),
                    };
                }
            }

            var pdf = writer.ToBytes(request.Html);
            return new HostResponse(request.Id, Pdf: Convert.ToBase64String(pdf));
        }
        catch (FactsPdfException ex)
        {
            var prefix = $"{ex.Code}: ";
            var message = ex.Message.StartsWith(prefix, StringComparison.Ordinal)
                ? ex.Message[prefix.Length..]
                : ex.Message;
            return new HostResponse(request.Id, Code: ex.Code, Message: message);
        }
        catch (Exception ex)
        {
            return new HostResponse(request.Id, Crash: FormatCrash(ex));
        }
    }

    private static string FormatCrash(Exception ex)
    {
        var type = ex.GetType().FullName ?? ex.GetType().Name;
        var firstFrame = ex.StackTrace?
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        return string.IsNullOrEmpty(firstFrame)
            ? $"{type}: {ex.Message}"
            : $"{type}: {ex.Message} {firstFrame}";
    }
}
