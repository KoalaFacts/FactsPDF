using System.Globalization;
using System.Reflection;
using System.Text;
using FactsPDF.Configuration;

namespace FactsPDF.CommandLine;

/// <summary>CLI boundary: explicit file access, bounded input decoded as Chrome decodes it (BOM, meta charset, UTF-8) and atomic file replacement.</summary>
public static class CliApplication
{
    private const string Usage = "Usage: FactsPDF.Cli <input.html|-> <output.pdf|-> [--overwrite] [--page-size a4|letter] [--landscape] [--page-width length --page-height length] [--margin 0|length] [--title text] [--author text] [--subject text] [--keywords text] [--subset-fonts] [--chrome-platform linux|windows|macos] [--page-numbers] [--header-text text] [--footer-text text] [--page-furniture path.json] [--font path.ttf ...] [--font-bold path.ttf ...] [--font-italic path.ttf ...] [--font-bold-italic path.ttf ...] [--font-face path ...] [--font-family name=path ...] [--font-generic generic=family ...] [--font-resource url=path ...] [--image name=path ...] [--strict true|false] [--skip-unsupported] [--stylesheet href=path ...] [--max-input-characters n] [--max-elements n] [--max-depth n] [--max-pages n] [--max-output-bytes n] [--max-css-characters n] [--max-css-selectors n] [--max-css-declarations n] [--max-css-match-operations n] [--max-css-syntax-nodes n] [--max-css-custom-properties n] [--max-image-resources n] [--max-total-image-bytes n] [--untagged]\n" +
        "Usage: FactsPDF.Cli --help\n" +
        "Usage: FactsPDF.Cli --version\n" +
        "Browser-free business-report HTML/CSS subset (inline CSS and embedded <style> rules). Supply static TrueType fonts for simple Unicode/Chinese text.\n" +
        "--page-size selects A4 (default, 595.28 x 841.89pt) or US Letter (612 x 792pt); --landscape swaps the physical page axes.\n" +
        "--page-width and --page-height must be supplied together, each 72-14400pt in pt/px/mm/cm/in/pc/q; do not combine with --page-size or --landscape.\n" +
        "--margin sets one uniform margin (0 or pt/px/mm/cm/in/pc/q; default 36pt) in the selected physical page size.\n" +
        "--title/--author/--subject/--keywords set optional UTF-16 PDF Info metadata (1-1024 units each); only the page title element supplies a Title when --title is omitted.\n" +
        "A CSS @page rule (size, margins, top/bottom margin boxes) applies when these options are omitted; an option that disagrees with it fails FPDF1206.\n" +
        "Margin boxes cannot be combined with --page-furniture, --page-numbers, --header-text or --footer-text. No printer bleed or content scaling.\n" +
        "--subset-fonts embeds only needed glyphs where permitted; default is full embedding.\n" +
        "--chrome-platform places text at the height Chrome gives it on linux (default, on every machine), windows or macos.\n" +
        "--untagged writes an untagged PDF; by default the PDF is tagged (structure tree, language from html lang, title from the title element).\n" +
        "--page-numbers adds normal 10pt decimal numbers in the existing bottom margin; default is off.\n" +
        "--header-text/--footer-text consume the next literal argument (including empty or --prefixed text); single-line, at most 1024 UTF-16 units.\n" +
        "Text is centered in existing margins; with --page-numbers the footer is text | N. Overflow fails; no wrapping.\n" +
        "--page-furniture reads one explicit strict UTF-8 JSON file (at most 65536 bytes including BOM) for styled regions, {page}/{pages}, and first-page replacement.\n" +
        "Structured furniture cannot be combined with --page-numbers, --header-text or --footer-text, including empty legacy text.\n" +
        "Repeat each font option for its independent ordered fallback chain (at most eight paths total). '-' reads stdin or writes binary PDF to stdout.\n" +
        "--font-face path registers a face under its name-table family names, --font-family name=path under a name you choose, for CSS font-family matching; --font-generic generic=family maps serif, sans-serif, monospace, cursive, fantasy, system-ui or math to a registered family; --font-resource url=path binds the exact url() text of an @font-face src (at most 32 such fonts; TTF, WOFF, WOFF2 or the first face of a TTC; never downloaded).\n" +
        "--image name=path supplies an explicit JPEG, supported static PNG or SVG resource (at most 16; no network downloads). Format is detected from content.\n" +
        "--stylesheet href=path supplies the UTF-8 CSS text of an external stylesheet that <link rel=stylesheet href> or @import names by this exact href (at most 16; nothing is downloaded).\n" +
        "--strict true (default) fails on every CSS construct that is not rendered exactly. --strict false (also --strict=false) drops CSS that Chrome drops (invalid per the CSS specifications, or defined by one and not read by Chrome), prints each as a warning on stderr and still exits 0; valid but unsupported CSS still fails, except in a style rule that selects no element.\n" +
        "--skip-unsupported also leaves out CSS declarations and HTML attributes that are not implemented, prints each as a \"skipped\" line on stderr and still exits 0; the PDF may differ from a browser's page where a line points. It implies --strict false.\n" +
        "--version prints the built CLI informational version for deployment and support; no document or resources are read.\n";

    public static int Run(string[] args, Stream input, Stream output, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args); ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output); ArgumentNullException.ThrowIfNull(error);
        string? temporary = null;
        string? html = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (args.Length == 1 && args[0] is "--help" or "-h") { output.Write(Encoding.UTF8.GetBytes(Usage)); return 0; }
            if (args.Length == 1 && args[0] == "--version")
            {
                var version = typeof(CliApplication).Assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (string.IsNullOrWhiteSpace(version))
                    throw new InvalidOperationException("The CLI assembly has no informational build version.");
                output.Write(Encoding.UTF8.GetBytes("FactsPDF.Cli " + version + "\n"));
                return 0;
            }
            var paths = new List<string>(); var fontPaths = new List<(int Role, string Path)>(); var overwrite = false; var subsetFonts = false; var pageNumbers = false; var untagged = false; ChromePlatform? chromePlatform = null;
            string? pageSize = null; var landscape = false; double? requestedMargin = null;
            double? requestedPageWidth = null; double? requestedPageHeight = null;
            string? headerText = null; string? footerText = null; string? furniturePath = null;
            string? title = null; string? author = null; string? subject = null; string? keywords = null;
            bool? strict = null;
            var skipUnsupported = false;
            int? maxInputCharacters = null, maxElements = null, maxDepth = null, maxPages = null, maxOutputBytes = null;
            int? maxCssCharacters = null, maxCssSelectors = null, maxCssDeclarations = null, maxCssMatchOperations = null, maxCssSyntaxNodes = null, maxCssCustomProperties = null;
            int? maxImageResources = null, maxTotalImageBytes = null;
            var imagePaths = new Dictionary<string, string>(StringComparer.Ordinal);
            var stylesheetPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            var familyFonts = new List<(string Option, string? Key, string Path)>();
            var genericFamilies = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (arg == "--overwrite" && !overwrite) overwrite = true;
                else if (arg == "--landscape" && !landscape) landscape = true;
                else if (arg == "--page-size" && pageSize is null)
                {
                    if (++i >= args.Length || !(args[i].Equals("a4", StringComparison.OrdinalIgnoreCase) || args[i].Equals("letter", StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("--page-size requires a4 or letter.");
                    pageSize = args[i].ToLowerInvariant();
                }
                else if (arg == "--page-width" && requestedPageWidth is null)
                {
                    if (++i >= args.Length)
                        throw new ArgumentException("--page-width requires a physical length in pt, px, mm, cm, in, pc or q.");
                    requestedPageWidth = ParsePageDimension(args[i], "--page-width");
                }
                else if (arg == "--page-height" && requestedPageHeight is null)
                {
                    if (++i >= args.Length)
                        throw new ArgumentException("--page-height requires a physical length in pt, px, mm, cm, in, pc or q.");
                    requestedPageHeight = ParsePageDimension(args[i], "--page-height");
                }
                else if (arg == "--margin" && requestedMargin is null)
                {
                    if (++i >= args.Length)
                        throw new ArgumentException("--margin requires 0 or a nonnegative length in pt, px, mm, cm, in, pc or q.");
                    requestedMargin = ParseMargin(args[i]);
                }
                else if (arg == "--title" && title is null) title = ReadMetadataArgument(args, ref i, "--title");
                else if (arg == "--author" && author is null) author = ReadMetadataArgument(args, ref i, "--author");
                else if (arg == "--subject" && subject is null) subject = ReadMetadataArgument(args, ref i, "--subject");
                else if (arg == "--keywords" && keywords is null) keywords = ReadMetadataArgument(args, ref i, "--keywords");
                else if (arg == "--subset-fonts" && !subsetFonts) subsetFonts = true;
                else if (arg == "--chrome-platform" && chromePlatform is null)
                    chromePlatform = (++i < args.Length ? args[i].ToLowerInvariant() : null) switch
                    {
                        "linux" => ChromePlatform.Linux,
                        "windows" => ChromePlatform.Windows,
                        "macos" => ChromePlatform.MacOS,
                        _ => throw new ArgumentException("--chrome-platform requires linux, windows or macos."),
                    };
                else if (arg == "--untagged" && !untagged) untagged = true;
                else if (arg == "--page-numbers" && !pageNumbers) pageNumbers = true;
                else if (arg == "--header-text" && headerText is null)
                {
                    if (++i >= args.Length) throw new ArgumentException("--header-text requires a literal text argument.");
                    headerText = args[i];
                }
                else if (arg == "--footer-text" && footerText is null)
                {
                    if (++i >= args.Length) throw new ArgumentException("--footer-text requires a literal text argument.");
                    footerText = args[i];
                }
                else if (arg == "--page-furniture")
                {
                    if (furniturePath is not null) throw new ArgumentException("PageFurniture: --page-furniture may appear only once.");
                    if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i] == "-" || args[i].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException("PageFurniture: --page-furniture requires an explicit JSON file path.");
                    furniturePath = Path.GetFullPath(args[i]);
                }
                else if (arg is "--font" or "--font-bold" or "--font-italic" or "--font-bold-italic")
                {
                    if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i] == "-" || args[i].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException($"{arg} requires an explicit font file path.");
                    if (fontPaths.Count >= 8) throw new ArgumentException("At most eight font paths are allowed.");
                    var role = arg switch { "--font-bold" => 1, "--font-italic" => 2, "--font-bold-italic" => 3, _ => 0 };
                    fontPaths.Add((role, Path.GetFullPath(args[i])));
                }
                else if (arg == "--skip-unsupported" && !skipUnsupported) skipUnsupported = true;
                else if ((arg == "--strict" || arg.StartsWith("--strict=", StringComparison.Ordinal)) && strict is null)
                {
                    string value;
                    if (arg == "--strict")
                    {
                        if (++i >= args.Length) throw new ArgumentException("--strict requires true or false.");
                        value = args[i];
                    }
                    else value = arg["--strict=".Length..];
                    strict = value.Equals("true", StringComparison.OrdinalIgnoreCase) ? true
                        : value.Equals("false", StringComparison.OrdinalIgnoreCase) ? false
                        : throw new ArgumentException("--strict requires true or false.");
                }
                else if (arg is "--font-face" or "--font-family" or "--font-resource")
                {
                    if (++i >= args.Length) throw new ArgumentException($"{arg} requires {(arg == "--font-face" ? "a font file path" : arg == "--font-family" ? "name=path" : "url=path")}.");
                    string? key = null; var path = args[i];
                    if (arg != "--font-face")
                    {
                        var equal = arg == "--font-resource" ? args[i].LastIndexOf('=') : args[i].IndexOf('=');
                        if (equal <= 0) throw new ArgumentException($"{arg} requires {(arg == "--font-family" ? "name=path" : "url=path")}.");
                        key = args[i][..equal]; path = args[i][(equal + 1)..];
                    }
                    if (string.IsNullOrWhiteSpace(path) || path == "-" || path.StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException($"{arg} requires an explicit font file path.");
                    if (familyFonts.Count >= 32) throw new ArgumentException("At most 32 --font-face, --font-family and --font-resource fonts are allowed.");
                    familyFonts.Add((arg, key, Path.GetFullPath(path)));
                }
                else if (arg == "--font-generic")
                {
                    if (++i >= args.Length) throw new ArgumentException("--font-generic requires generic=family.");
                    var equal = args[i].IndexOf('=');
                    if (equal <= 0 || equal == args[i].Length - 1) throw new ArgumentException("--font-generic requires generic=family.");
                    if (!genericFamilies.TryAdd(args[i][..equal].Trim().ToLowerInvariant(), args[i][(equal + 1)..]))
                        throw new ArgumentException("Each generic family may be mapped once.");
                }
                else if (arg == "--image")
                {
                    if (++i >= args.Length) throw new ArgumentException("--image requires name=path.");
                    var equal = args[i].IndexOf('=');
                    if (equal <= 0) throw new ArgumentException("--image requires name=path.");
                    var name = args[i][..equal]; var path = args[i][(equal + 1)..];
                    if (!ImageName(name) || string.IsNullOrWhiteSpace(path) || path == "-" || path.StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException("--image requires a valid explicit name and file path.");
                    if (imagePaths.Count >= 128 || !imagePaths.TryAdd(name, Path.GetFullPath(path)))
                        throw new ArgumentException("At most 128 uniquely named images are allowed.");
                }
                else if (arg == "--stylesheet")
                {
                    if (++i >= args.Length) throw new ArgumentException("--stylesheet requires href=path.");
                    var equal = args[i].IndexOf('=');
                    if (equal <= 0) throw new ArgumentException("--stylesheet requires href=path.");
                    var href = args[i][..equal]; var path = args[i][(equal + 1)..];
                    if (string.IsNullOrWhiteSpace(path) || path == "-" || path.StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException("--stylesheet requires an href and a file path.");
                    if (stylesheetPaths.Count >= 16 || !stylesheetPaths.TryAdd(href, Path.GetFullPath(path)))
                        throw new ArgumentException("At most 16 stylesheets with distinct hrefs are allowed.");
                }
                else if (arg is "--max-input-characters" or "--max-elements" or "--max-depth" or "--max-pages" or "--max-output-bytes"
                    or "--max-css-characters" or "--max-css-selectors" or "--max-css-declarations" or "--max-css-match-operations"
                    or "--max-css-syntax-nodes" or "--max-css-custom-properties"
                    or "--max-image-resources" or "--max-total-image-bytes")
                {
                    if (++i >= args.Length || !int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out var limit) || limit <= 0)
                        throw new ArgumentException($"{arg} requires a positive integer.");
                    switch (arg)
                    {
                        case "--max-input-characters": if (maxInputCharacters.HasValue) throw new ArgumentException("Unknown or repeated option."); maxInputCharacters = limit; break;
                        case "--max-elements": if (maxElements.HasValue) throw new ArgumentException("Unknown or repeated option."); maxElements = limit; break;
                        case "--max-depth": if (maxDepth.HasValue) throw new ArgumentException("Unknown or repeated option."); maxDepth = limit; break;
                        case "--max-pages": if (maxPages.HasValue) throw new ArgumentException("Unknown or repeated option."); maxPages = limit; break;
                        case "--max-css-characters": if (maxCssCharacters.HasValue) throw new ArgumentException("Unknown or repeated option."); maxCssCharacters = limit; break;
                        case "--max-css-selectors": if (maxCssSelectors.HasValue) throw new ArgumentException("Unknown or repeated option."); maxCssSelectors = limit; break;
                        case "--max-css-declarations": if (maxCssDeclarations.HasValue) throw new ArgumentException("Unknown or repeated option."); maxCssDeclarations = limit; break;
                        case "--max-css-match-operations": if (maxCssMatchOperations.HasValue) throw new ArgumentException("Unknown or repeated option."); maxCssMatchOperations = limit; break;
                        case "--max-css-syntax-nodes": if (maxCssSyntaxNodes.HasValue) throw new ArgumentException("Unknown or repeated option."); maxCssSyntaxNodes = limit; break;
                        case "--max-css-custom-properties": if (maxCssCustomProperties.HasValue) throw new ArgumentException("Unknown or repeated option."); maxCssCustomProperties = limit; break;
                        case "--max-image-resources": if (maxImageResources.HasValue) throw new ArgumentException("Unknown or repeated option."); maxImageResources = limit; break;
                        case "--max-total-image-bytes": if (maxTotalImageBytes.HasValue) throw new ArgumentException("Unknown or repeated option."); maxTotalImageBytes = limit; break;
                        default: if (maxOutputBytes.HasValue) throw new ArgumentException("Unknown or repeated option."); maxOutputBytes = limit; break;
                    }
                }
                else if (arg.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Unknown or repeated option.");
                else paths.Add(arg);
            }
            if (paths.Count != 2) throw new ArgumentException("Specify input and output paths.");
            if (furniturePath is not null && (pageNumbers || headerText is not null || footerText is not null))
                throw new ArgumentException("PageFurniture cannot be combined with legacy page-number, header-text or footer-text options.");
            var source = paths[0] == "-" ? null : Path.GetFullPath(paths[0]);
            var destination = paths[1] == "-" ? null : Path.GetFullPath(paths[1]);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (destination is not null && (source is not null && string.Equals(source, destination, comparison)
                || fontPaths.Any(path => string.Equals(path.Path, destination, comparison))
                || familyFonts.Any(font => string.Equals(font.Path, destination, comparison))
                || imagePaths.Values.Any(path => string.Equals(path, destination, comparison))
                || stylesheetPaths.Values.Any(path => string.Equals(path, destination, comparison))
                || furniturePath is not null && string.Equals(furniturePath, destination, comparison)))
                throw new ArgumentException("Output must be different from the input HTML and every supplied font, image or PageFurniture file.");
            if (destination is not null && File.Exists(destination) && !overwrite)
                throw new IOException("Destination exists. Use --overwrite to replace it after a successful conversion.");

            PdfPageFurniture? furniture = null;
            if (furniturePath is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var configStream = File.OpenRead(furniturePath);
                furniture = ReadPageFurniture(configStream, cancellationToken);
            }
            if (requestedPageWidth.HasValue != requestedPageHeight.HasValue)
                throw new ArgumentException("--page-width and --page-height must be provided together.");
            if (requestedPageWidth.HasValue && (pageSize is not null || landscape))
                throw new ArgumentException("Custom --page-width/--page-height cannot be combined with --page-size or --landscape.");
            var (pageWidth, pageHeight) = pageSize == "letter" ? (612d, 792d) : (595.28d, 841.89d);
            if (landscape) (pageWidth, pageHeight) = (pageHeight, pageWidth);
            if (requestedPageWidth.HasValue)
                (pageWidth, pageHeight) = (requestedPageWidth.Value, requestedPageHeight!.Value);
            var margin = requestedMargin ?? 36d;
            if (2 * margin >= Math.Min(pageWidth, pageHeight))
                throw new ArgumentException("--margin must be less than half the shorter physical page dimension.");
            // Converts through the public SDK; engine defaults bound how much font/image data is read.
            var defaults = Pdf.Write().Options;
            // Only page options given on the command line are explicit, so a CSS @page rule may set
            // the others; an explicit option that disagrees with @page fails FPDF1206.
            var writer = Pdf.Write()
                .WithPage(p =>
                {
                    if (pageSize is not null || landscape || requestedPageWidth.HasValue) p.Size(pageWidth, pageHeight);
                    if (requestedMargin.HasValue) p.Margin(margin);
                })
                .WithMetadata(m =>
                {
                    if (title is not null) m.Title(title);
                    if (author is not null) m.Author(author);
                    if (subject is not null) m.Subject(subject);
                    if (keywords is not null) m.Keywords(keywords);
                });
            if (maxInputCharacters.HasValue || maxElements.HasValue || maxDepth.HasValue || maxPages.HasValue || maxOutputBytes.HasValue
                || maxCssCharacters.HasValue || maxCssSelectors.HasValue || maxCssDeclarations.HasValue || maxCssMatchOperations.HasValue || maxCssSyntaxNodes.HasValue || maxCssCustomProperties.HasValue
                || maxImageResources.HasValue || maxTotalImageBytes.HasValue)
                writer = writer.WithLimits(l =>
                {
                    if (maxInputCharacters.HasValue) l.MaxInputCharacters(maxInputCharacters.Value);
                    if (maxElements.HasValue) l.MaxElements(maxElements.Value);
                    if (maxDepth.HasValue) l.MaxDepth(maxDepth.Value);
                    if (maxPages.HasValue) l.MaxPages(maxPages.Value);
                    if (maxOutputBytes.HasValue) l.MaxOutputBytes(maxOutputBytes.Value);
                    if (maxCssCharacters.HasValue) l.MaxCssCharacters(maxCssCharacters.Value);
                    if (maxCssSelectors.HasValue) l.MaxCssSelectors(maxCssSelectors.Value);
                    if (maxCssDeclarations.HasValue) l.MaxCssDeclarations(maxCssDeclarations.Value);
                    if (maxCssMatchOperations.HasValue) l.MaxCssMatchOperations(maxCssMatchOperations.Value);
                    if (maxCssSyntaxNodes.HasValue) l.MaxCssSyntaxNodes(maxCssSyntaxNodes.Value);
                    if (maxCssCustomProperties.HasValue) l.MaxCssCustomProperties(maxCssCustomProperties.Value);
                    if (maxImageResources.HasValue) l.MaxImageResources(maxImageResources.Value);
                    if (maxTotalImageBytes.HasValue) l.MaxTotalImageBytes(maxTotalImageBytes.Value);
                });
            if (headerText is not null) writer = writer.WithHeaderText(headerText);
            if (footerText is not null) writer = writer.WithFooterText(footerText);
            if (pageNumbers) writer = writer.WithPageNumbers();
            if (furniture is not null) writer = writer.WithPageFurniture(furniture);
            PdfWarnings? warnings = null;
            if (skipUnsupported && strict == true) throw new ArgumentException("--skip-unsupported cannot be combined with --strict true.");
            if (strict == false || skipUnsupported) writer = writer.WithStrict(false).WithUnsupportedSkipped(skipUnsupported).WithWarnings(report => warnings = report);
            var fonts = Enumerable.Range(0, 4).Select(_ => new List<PdfFont>()).ToArray(); long totalFontBytes = 0;
            foreach (var (role, path) in fontPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var fontStream = File.OpenRead(path);
                var remaining = defaults.MaxTotalFontBytes - totalFontBytes;
                if (remaining <= 0) throw new FactsPdfException("FPDF1503", "Fonts exceed MaxTotalFontBytes.");
                var font = PdfFont.FromStream(fontStream, (int)Math.Min(PdfFont.DefaultMaxBytes, remaining), cancellationToken);
                fonts[role].Add(font); totalFontBytes += font.ByteLength;
            }
            if (untagged) writer = writer.WithTaggedPdf(false);
            // Registered families, generic mappings and @font-face resources load the same way and
            // share the total font budget; a path given twice loads once.
            var loaded = new Dictionary<string, PdfFont>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var registered = new List<(string Option, string? Key, PdfFont Font)>();
            foreach (var (option, key, path) in familyFonts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!loaded.TryGetValue(path, out var font))
                {
                    using var fontStream = File.OpenRead(path);
                    var remaining = defaults.MaxTotalFontBytes - totalFontBytes;
                    if (remaining <= 0) throw new FactsPdfException("FPDF1503", "Fonts exceed MaxTotalFontBytes.");
                    font = PdfFont.FromStream(fontStream, (int)Math.Min(PdfFont.DefaultMaxBytes, remaining), cancellationToken);
                    loaded.Add(path, font); totalFontBytes += font.ByteLength;
                }
                registered.Add((option, key, font));
            }
            writer = writer.WithFonts(f =>
            {
                f.Regular([.. fonts[0]]).Bold([.. fonts[1]]).Italic([.. fonts[2]]).BoldItalic([.. fonts[3]]);
                foreach (var (option, key, font) in registered)
                {
                    if (option == "--font-face") f.Faces(font);
                    else if (option == "--font-family") f.Family(key!, font);
                }
                foreach (var (generic, family) in genericFamilies) f.Generic(generic, family);
                if (subsetFonts) f.Subset();
                if (chromePlatform is { } platform) f.MatchChromeOn(platform);
            });
            foreach (var (option, key, font) in registered)
                if (option == "--font-resource") writer = writer.WithFontResource(key!, font);
            var totalImageBytes = 0;
            foreach (var (name, path) in imagePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remaining = defaults.MaxTotalImageBytes - totalImageBytes;
                if (remaining <= 0) throw new FactsPdfException("FPDF1603", "Images exceed MaxTotalImageBytes.");
                using var imageStream = File.OpenRead(path);
                var image = PdfImage.FromStream(imageStream, new PdfImageLimits { MaxBytes = Math.Min(8_388_608, remaining) }, cancellationToken);
                writer = writer.WithImage(name, image); totalImageBytes += image.ByteLength;
            }
            var stylesheetCharacters = 0;
            foreach (var (href, path) in stylesheetPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remaining = defaults.MaxCssCharacters - stylesheetCharacters;
                if (remaining <= 0) throw new FactsPdfException("FPDF1205", "Supplied stylesheets exceed MaxCssCharacters.");
                using var cssStream = File.OpenRead(path);
                var css = ReadInput(cssStream, remaining, cancellationToken);
                writer = writer.WithStylesheet(href, css); stylesheetCharacters += css.Length;
            }
            if (source is null) html = ReadInput(input, maxInputCharacters ?? defaults.MaxInputCharacters, cancellationToken);
            else { using var file = File.OpenRead(source); html = ReadInput(file, maxInputCharacters ?? defaults.MaxInputCharacters, cancellationToken); }
            PdfWriteResult result;
            if (destination is null) result = writer.ToStream(html, output, cancellationToken);
            else
            {
                temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".factspdf-{Guid.NewGuid():N}.tmp");
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { result = writer.ToStream(html, file, cancellationToken); file.Flush(flushToDisk: true); }
                cancellationToken.ThrowIfCancellationRequested(); File.Move(temporary, destination, overwrite); temporary = null;
            }
            if (warnings is not null) WriteWarnings(error, html, warnings);
            error.WriteLine($"Wrote {result.PageCount} page(s), {result.BytesWritten} bytes."); return 0;
        }
        catch (OperationCanceledException) { error.WriteLine("Conversion cancelled."); return 130; }
        catch (FactsPdfException ex)
        {
            error.WriteLine(ex.Message);
            if (html is not null && ex.SourceOffset >= 0 && ex.SourceOffset <= html.Length)
                error.WriteLine(DescribeLocation(html, ex.SourceOffset));
            // Static, code-based guidance only: never interpret customer text as a command.
            var hint = ex.Code switch
            {
                "FPDF1301" => "Supply a trusted static TrueType font covering this text with --font path.ttf; fonts are not discovered or downloaded automatically.",
                "FPDF1504" => "Add a font covering the reported character to the matching fallback chain: --font, --font-bold, --font-italic or --font-bold-italic. Fallback stays within its role.",
                "FPDF1505" => "Check the font licence and OS/2 fsType. Supply a different trusted TrueType font allowing installable/editable embedding; never alter permission bits or bypass the restriction.",
                "FPDF1507" => "Supply a regular font with --font (bold and italic are synthesized from it like Chrome) or the requested style with --font-bold, --font-italic or --font-bold-italic; the built-in font has no styles.",
                "FPDF1508" => "Bind the exact url() text of the @font-face src with --font-resource url=path. Fonts are never downloaded.",
                "FPDF1604" => "Bind the exact case-sensitive HTML src name with --image name=path to a supported PNG, JPEG or SVG. HTML does not load files or URLs automatically.",
                _ => null
            };
            if (hint is not null) error.WriteLine("Hint: " + hint + " See https://github.com/KoalaFacts/FactsPDF/blob/main/docs/first-use-troubleshooting.md.");
            return 3;
        }
        catch (DecoderFallbackException ex) { error.WriteLine(ex.Message); return 3; }
        catch (ArgumentException ex) { error.WriteLine(ex.Message); error.Write(Usage); return 2; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        { error.WriteLine(ex.Message); return 4; }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { error.WriteLine("Could not remove temporary file: " + temporary); }
            }
        }
    }

    // One line per dropped construct, in source order, with the location strict mode would report.
    private static void WriteWarnings(TextWriter error, string html, PdfWarnings warnings)
    {
        foreach (var warning in warnings.Items)
        {
            var location = warning.SourceOffset >= 0 && warning.SourceOffset <= html.Length
                ? " " + DescribeLocation(html, warning.SourceOffset) : "";
            error.WriteLine($"{(warning.Skipped ? "skipped" : "warning")} {warning.Code}: {warning.Message}{location}");
        }
        if (warnings.TotalCount > warnings.Items.Count)
            error.WriteLine($"warning: {warnings.TotalCount - warnings.Items.Count} more CSS warning(s) were counted but not listed.");
    }

    // Reports only the position, never input text.
    private static string DescribeLocation(string html, int offset)
    {
        var (line, column) = html.LineAndColumnAt(offset);
        return $"Location: line {line}, column {column}.";
    }

    private static string ReadMetadataArgument(string[] args, ref int index, string option)
    {
        if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"{option} requires a literal text argument.");
        return args[index];
    }

    // This is a CLI physical-page argument, not a CSS declaration. It is
    // intentionally invariant-culture and rejects units/keywords we cannot
    // measure, rather than silently falling back to a default report margin.
    private static double ParseMargin(string value)
    {
        if (value == "0") return 0;
        // The CSS print units: 1pc = 12pt and 4q = 1mm (q is the only one-letter unit).
        var unitLength = value.EndsWith("q", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        double? scale = value.EndsWith("pt", StringComparison.OrdinalIgnoreCase) ? 1d
            : value.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? 0.75d
            : value.EndsWith("mm", StringComparison.OrdinalIgnoreCase) ? 72d / 25.4d
            : value.EndsWith("cm", StringComparison.OrdinalIgnoreCase) ? 72d / 2.54d
            : value.EndsWith("in", StringComparison.OrdinalIgnoreCase) ? 72d
            : value.EndsWith("pc", StringComparison.OrdinalIgnoreCase) ? 12d
            : unitLength == 1 ? 72d / 25.4d / 4d
            : null;
        if (!scale.HasValue || value.Length <= unitLength ||
            !double.TryParse(value.AsSpan(0, value.Length - unitLength),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var amount) ||
            !double.IsFinite(amount) || amount < 0)
            throw new ArgumentException("--margin requires 0 or a nonnegative finite length in pt, px, mm, cm, in, pc or q.");
        var points = amount * scale.Value;
        if (!double.IsFinite(points) || points > 14_400)
            throw new ArgumentException("--margin exceeds the supported physical-page limit.");
        return points;
    }

    // The public renderer already supports bounded, explicit PDF point geometry.
    // Validate CLI custom paper *before* reading customer HTML, fonts or images,
    // and do not silently clamp extreme or unmeasurable dimensions.
    private static double ParsePageDimension(string value, string option)
    {
        // Use decimal arithmetic for the declared *inclusive* physical page
        // bounds. Floating conversion factors (e.g. 72d / 25.4d) can turn
        // exactly 5080mm into 14400.000000000002pt and wrongly reject it.
        // Keeping rational units exact also ensures that values just outside
        // 72..14400pt are never admitted by an arbitrary epsilon.
        var unitLength = value.EndsWith("q", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        var unit = value.Length > unitLength ? value[^unitLength..].ToLowerInvariant() : "";
        if (!decimal.TryParse(value.AsSpan(0, Math.Max(0, value.Length - unitLength)),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var magnitude) || magnitude < 0)
            throw new ArgumentException($"{option} requires a finite physical length in pt, px, mm, cm, in, pc or q.");
        decimal points;
        try
        {
            points = unit switch
            {
                "pt" => magnitude,
                "px" => magnitude * 3m / 4m,
                "mm" => magnitude * 360m / 127m,
                "cm" => magnitude * 3600m / 127m,
                "in" => magnitude * 72m,
                "pc" => magnitude * 12m,
                "q" => magnitude * 90m / 127m,
                _ => throw new ArgumentException($"{option} requires a finite physical length in pt, px, mm, cm, in, pc or q.")
            };
        }
        catch (OverflowException)
        {
            throw new ArgumentException($"{option} exceeds the supported physical-page limit.");
        }
        if (points is < 72m or > 14_400m)
            throw new ArgumentException($"{option} must be between 72pt and 14400pt (1 to 200 inches).");
        return (double)points;
    }

    // Keep CLI parameter errors distinct from the core's resource diagnostics.
    private static bool ImageName(string name) => name.Length is >= 1 and <= 128 && char.IsAsciiLetterOrDigit(name[0])
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    // Never trusts Length/Seek, consumes at most the limit plus one sentinel byte,
    // and leaves the caller's stream open. The byte limit includes the optional BOM.
    private static PdfPageFurniture ReadPageFurniture(Stream input, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var bytes = new byte[PageFurnitureJson.MaxBytes];
        var used = 0;
        while (used < bytes.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = input.Read(bytes, used, Math.Min(4096, bytes.Length - used));
            cancellation.ThrowIfCancellationRequested();
            if (count == 0) return PageFurnitureJson.Parse(bytes.AsSpan(0, used), cancellation);
            used += count;
        }
        cancellation.ThrowIfCancellationRequested();
        Span<byte> sentinel = stackalloc byte[1];
        var extra = input.Read(sentinel);
        cancellation.ThrowIfCancellationRequested();
        if (extra != 0) throw new ArgumentException("PageFurniture must not exceed 65536 UTF-8 bytes, including a BOM.");
        return PageFurnitureJson.Parse(bytes, cancellation);
    }

    // Reads the bytes and decodes them as Chrome would (HtmlEncoding: a byte order mark, then a
    // meta charset in the prescan, then UTF-8). No encoding takes more than three bytes per UTF-16
    // unit, so more than three bytes per allowed character (plus a BOM) already exceeds the limit,
    // and reading stops there.
    private static string ReadInput(Stream input, int limit, CancellationToken cancellation)
    {
        var cap = 3L * limit + 3;
        using var bytes = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            cancellation.ThrowIfCancellationRequested(); var count = input.Read(buffer, 0, buffer.Length);
            if (count == 0) break;
            if (bytes.Length + count > cap) throw new FactsPdfException("FPDF1001", "HTML exceeds MaxInputCharacters.");
            bytes.Write(buffer, 0, count);
        }
        cancellation.ThrowIfCancellationRequested();
        var text = HtmlEncoding.Decode(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        if (text.Length > limit) throw new FactsPdfException("FPDF1001", "HTML exceeds MaxInputCharacters.");
        return text;
    }
}
