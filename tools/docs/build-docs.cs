#:package Markdig@1.6.0

// Renders the repo's Markdown docs into site/docs/ for couchdebrief.com.
// Run from the repo root: dotnet run tools/docs/build-docs.cs
// The Pages workflow runs it before uploading site/. The output is not committed.

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

const string Repo = "https://github.com/KifoPL/couch-debrief";

// Source file, URL slug (empty for the docs home), nav title, one line for the docs home.
Doc[] docs =
[
    new("README.md", "", "Overview", "What Couch Debrief does, how to get it and how to build it."),
    new("docs/changelog.md", "changelog", "Changelog", "What changed in each release."),
    new("CONTRIBUTING.md", "contributing", "Contributing", "Reporting bugs, building and sending pull requests."),
    new("THIRD-PARTY-NOTICES.md", "third-party-notices", "Third-party notices", "What the app ships and builds on, and their licenses."),
];

var root = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(root, "CouchDebrief.slnx")))
{
    Console.Error.WriteLine("Run this from the repo root.");
    return 1;
}

var outDir = Path.Combine(root, "site", "docs");
if (Directory.Exists(outDir)) Directory.Delete(outDir, recursive: true);
Directory.CreateDirectory(outDir);

var template = File.ReadAllText(Path.Combine(root, "tools", "docs", "page.html"));
var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();
var bySource = docs.ToDictionary(d => d.Source, StringComparer.OrdinalIgnoreCase);
var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

foreach (var doc in docs)
{
    var path = Path.Combine(root, doc.Source);
    var markdown = File.Exists(path)
        ? File.ReadAllText(path)
        : $"# {doc.Title}\n\nNothing here yet. The first release adds its notes to this page.\n";

    var ast = Markdown.Parse(markdown, pipeline);

    // The page title comes from the first heading; the template prints it, so drop it from the body.
    var h1 = ast.Descendants<HeadingBlock>().FirstOrDefault(h => h.Level == 1);
    var heading = h1?.Inline is { } inline ? PlainText(inline) : doc.Title;
    if (h1 is not null) ast.Remove(h1);

    foreach (var link in ast.Descendants<LinkInline>())
        link.Url = Rewrite(link.Url, doc, link.IsImage);

    var writer = new StringWriter();
    var renderer = new HtmlRenderer(writer);
    pipeline.Setup(renderer);
    renderer.Render(ast);

    var depth = doc.Slug.Length == 0 ? 1 : 2; // site/docs/ or site/docs/<slug>/
    var up = string.Concat(Enumerable.Repeat("../", depth));
    var html = template
        .Replace("{{title}}", Html(doc.Slug.Length == 0 ? "Docs" : heading))
        .Replace("{{heading}}", Html(heading))
        .Replace("{{description}}", Html(doc.Blurb))
        .Replace("{{canonical}}", $"https://couchdebrief.com/docs/{(doc.Slug.Length == 0 ? "" : doc.Slug + "/")}")
        .Replace("{{source}}", $"{Repo}/blob/main/{doc.Source}")
        .Replace("{{nav}}", Nav(doc, up))
        .Replace("{{body}}", doc.Slug == "changelog" ? Releases(writer.ToString()) : writer.ToString())
        .Replace("{{kind}}", doc.Slug == "changelog" ? "prose changelog" : "prose")
        .Replace("{{root}}", up);

    var target = Path.Combine(outDir, doc.Slug, "index.html");
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    File.WriteAllText(target, html, new UTF8Encoding(false));
    Console.WriteLine($"docs/{doc.Slug}{(doc.Slug.Length == 0 ? "" : "/")} <- {doc.Source}");
}

// Pictures the docs show are copied next to the pages, under the same repo path.
foreach (var asset in assets)
{
    var target = Path.Combine(outDir, "files", asset);
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    File.Copy(Path.Combine(root, asset), target, overwrite: true);
}

return 0;

// Links between published docs stay on the site; pictures are copied; anything else in the repo goes to GitHub.
string Rewrite(string? url, Doc from, bool isImage)
{
    if (string.IsNullOrEmpty(url) || url.StartsWith('#') || url.Contains("://") || url.StartsWith("mailto:")) return url ?? "";

    var hashAt = url.IndexOf('#');
    var (file, hash) = hashAt < 0 ? (url, "") : (url[..hashAt], url[hashAt..]);
    var fromDir = Path.GetDirectoryName(from.Source) ?? "";
    var repoPath = Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(root, fromDir, file))).Replace('\\', '/');
    var up = from.Slug.Length == 0 ? "" : "../";

    if (bySource.TryGetValue(repoPath, out var target))
        return (target.Slug.Length == 0 ? (up.Length == 0 ? "./" : up) : up + target.Slug + "/") + hash;

    if (isImage && File.Exists(Path.Combine(root, repoPath)))
    {
        assets.Add(repoPath);
        return up + "files/" + repoPath;
    }

    var kind = Directory.Exists(Path.Combine(root, repoPath)) ? "tree" : "blob";
    return $"{Repo}/{kind}/main/{repoPath}{hash}";
}

string Nav(Doc current, string up)
{
    var sb = new StringBuilder();
    foreach (var d in docs)
    {
        var href = up + "docs/" + (d.Slug.Length == 0 ? "" : d.Slug + "/");
        var aria = d == current ? " aria-current=\"page\"" : "";
        sb.Append($"<li><a href=\"{href}\"{aria}>{Html(d.Title)}</a></li>");
    }
    return sb.ToString();
}

static string PlainText(ContainerInline inline)
{
    var sb = new StringBuilder();
    foreach (var item in inline.Descendants<LiteralInline>()) sb.Append(item.Content.ToString());
    foreach (var code in inline.Descendants<CodeInline>()) sb.Append(code.Content);
    return sb.ToString();
}

// Keep a Changelog headings, "[1.2.0] - 2026-12-20" (the version may be a link), become the version with its date beside it.
static string Releases(string html) => Regex.Replace(html.Replace(">[Unreleased]</h2>", ">Unreleased</h2>"),
    @"<h2 id=""([^""]*)"">\[?(<a [^>]*>)?\[?([^<\]]+)\]?(</a>)?\]?\s*[-–]\s*(\d{4}-\d{2}-\d{2})</h2>",
    m => $"<h2 id=\"v{m.Groups[3].Value.Trim().TrimStart('v')}\">{m.Groups[2].Value}{m.Groups[3].Value}{m.Groups[4].Value} <time datetime=\"{m.Groups[5].Value}\">{DateTime.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture):d MMMM yyyy}</time></h2>");

static string Html(string text) => WebUtility.HtmlEncode(text);

record Doc(string Source, string Slug, string Title, string Blurb);
