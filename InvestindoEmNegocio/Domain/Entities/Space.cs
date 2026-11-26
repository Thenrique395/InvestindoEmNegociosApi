using InvestindoEmNegocio.Domain.Common;

namespace InvestindoEmNegocio.Domain.Entities;

/// <summary>
/// Partição técnica dos dados financeiros. Desde 2026-11-23 (DEC-3) cada usuário tem um único
/// espaço, o padrão, criado no cadastro e invisível na interface. A funcionalidade de vários
/// espaços com senha foi removida; Família/CNPJ serão um projeto próprio.
/// </summary>
public class Space : ISoftDeletable
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid UserId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public bool IsDefault { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? DeletedAt { get; private set; }

    private Space() { }

    public Space(Guid userId, string name, bool isDefault = false)
    {
        UserId = userId;
        Rename(name);
        IsDefault = isDefault;
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Nome do espaço é obrigatório.");
        Name = name.Trim();
        UpdatedAt = DateTime.UtcNow;
    }


    public void MarkDeleted(DateTime nowUtc)
    {
        DeletedAt = nowUtc;
        UpdatedAt = nowUtc;
    }
}
