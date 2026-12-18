using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace S1Studio;

internal static class StaticSite
{
    // Index only files in the static export. A request path never becomes a filesystem path.
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "site");
    private static readonly FileExtensionContentTypeProvider Types = new();
    private static readonly Dictionary<string, Lazy<Asset>> Files =
        Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .ToDictionary(file => "/" + Path.GetRelativePath(Root, file).Replace('\\', '/'),
                file => new Lazy<Asset>(() => Load(file)), StringComparer.Ordinal);

    private sealed record Asset(byte[] Bytes, string Mime, string Tag, byte[]? Brotli);

    private static Asset Load(string file)
    {
        var bytes = File.ReadAllBytes(file);
        var tag = "W/\"" + Convert.ToHexString(SHA256.HashData(bytes)) + "\"";
        if (!Types.TryGetContentType(file, out var mime))
            mime = file.EndsWith(".webmanifest") ? "application/manifest+json" : "application/octet-stream";

        if (bytes.Length < 1024 || Path.GetExtension(file) is not (".html" or ".js" or ".css" or ".txt" or ".svg"))
            return new(bytes, mime, tag, null);
        using var buffer = new MemoryStream();
        using (var stream = new BrotliStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            stream.Write(bytes);
        return new(bytes, mime, tag, buffer.ToArray());
    }

    public static IActionResult Serve(HttpRequest request, string path)
    {
        if (path.Length == 0) path = "/index.html";
        if (!Files.TryGetValue(path, out var entry) && !Files.TryGetValue(path + ".html", out entry))
            return new NotFoundResult();

        var asset = entry.Value;
        var response = request.HttpContext.Response;
        response.Headers.CacheControl = path.StartsWith("/_next/static/", StringComparison.Ordinal)
            ? "public,max-age=31536000,immutable" : "no-cache";
        response.Headers.ETag = asset.Tag;
        response.Headers.Vary = "Accept-Encoding";
        response.Headers.XContentTypeOptions = "nosniff";
        var headers = request.GetTypedHeaders();
        if (headers.IfNoneMatch?.Any(tag => tag.ToString() == asset.Tag || tag == EntityTagHeaderValue.Any) == true)
            return new StatusCodeResult(304);

        var bytes = asset.Bytes;
        if (asset.Brotli != null && headers.AcceptEncoding?.Any(item =>
                item.Value.Equals("br", StringComparison.OrdinalIgnoreCase) && item.Quality != 0) == true)
        {
            response.Headers.ContentEncoding = "br";
            bytes = asset.Brotli;
        }
        return new FileContentResult(bytes, asset.Mime);
    }
}
