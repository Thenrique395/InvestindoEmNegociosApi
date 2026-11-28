using InvestindoEmNegocio.Application.Exceptions;
using Microsoft.AspNetCore.Http;

namespace InvestindoEmNegocio.Infrastructure.Services;

/// <summary>
/// Confere se os primeiros bytes do arquivo batem com o tipo declarado. O Content-Type vem do
/// navegador e pode ser qualquer coisa: um executável enviado como "image/png" era gravado e
/// servido de volta como imagem (achado pela bateria contra a API real).
/// </summary>
public static class FileSignature
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool Matches(string contentType, ReadOnlySpan<byte> header) => contentType.ToLowerInvariant() switch
    {
        "image/png" => header.Length >= 8 && header[..8].SequenceEqual(Png),
        "image/jpeg" => header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
        "image/webp" => header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8),
        "application/pdf" => header.Length >= 4 && header[..4].SequenceEqual("%PDF"u8),
        _ => false
    };

    /// <summary>Grava o arquivo em <paramref name="destino"/> só se o conteúdo for do tipo declarado.</summary>
    public static async Task CopyCheckedAsync(Stream content, string contentType, string destino, CancellationToken cancellationToken)
    {
        var header = new byte[12];
        var lidos = 0;
        while (lidos < header.Length)
        {
            var n = await content.ReadAsync(header.AsMemory(lidos), cancellationToken);
            if (n == 0) break;
            lidos += n;
        }

        if (!Matches(contentType, header.AsSpan(0, lidos)))
            throw new AppProblemException("Arquivo inválido", "O conteúdo do arquivo não corresponde ao formato informado.", StatusCodes.Status400BadRequest);

        await using var fileStream = File.Create(destino);
        await fileStream.WriteAsync(header.AsMemory(0, lidos), cancellationToken);
        await content.CopyToAsync(fileStream, cancellationToken);
    }
}
