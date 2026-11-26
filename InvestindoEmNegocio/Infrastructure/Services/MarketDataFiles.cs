using System.IO.Compression;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace InvestindoEmNegocio.Infrastructure.Services;

internal static class MarketDataFiles
{
    public static async Task<MemoryStream> DownloadAsync(HttpClient client, string url, CancellationToken ct)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        const int maxBytes = 100 * 1024 * 1024;
        if (response.Content.Headers.ContentLength > maxBytes) throw new InvalidDataException("Arquivo de cotações excede limite.");
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        var output = new MemoryStream();
        try
        {
            var buffer = new byte[81920];
            int n;
            while ((n = await input.ReadAsync(buffer, ct)) != 0)
            {
                if (output.Length + n > maxBytes) throw new InvalidDataException("Arquivo de cotações excede limite.");
                await output.WriteAsync(buffer.AsMemory(0, n), ct);
            }
            output.Position = 0;
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    public static IEnumerable<string[]> Csv(Stream stream, CancellationToken ct)
    {
        using var parser = new TextFieldParser(stream, Encoding.UTF8, true, leaveOpen: true);
        parser.SetDelimiters(";");
        parser.HasFieldsEnclosedInQuotes = true;
        while (!parser.EndOfData)
        {
            ct.ThrowIfCancellationRequested();
            var row = parser.ReadFields();
            if (row is not null) yield return row;
        }
    }

    public static ZipArchiveEntry SingleFile(ZipArchive archive)
    {
        var files = archive.Entries.Where(e => e.Length > 0 && !e.FullName.EndsWith('/')).ToArray();
        if (files.Length != 1 || files[0].Length > 400L * 1024 * 1024)
            throw new InvalidDataException("Arquivo ZIP de cotações inválido.");
        return files[0];
    }
}
