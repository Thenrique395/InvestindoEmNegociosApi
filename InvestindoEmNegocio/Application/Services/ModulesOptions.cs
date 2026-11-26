using InvestindoEmNegocio.Domain.Security;

namespace InvestindoEmNegocio.Application.Services;

/// <summary>Seção <c>Modules</c> do appsettings. Ver <see cref="AppModules"/>.</summary>
public sealed class ModulesOptions
{
    public const string SectionName = "Modules";

    /// <summary>Nomes de <see cref="AppModules"/> desligados. Lista vazia = tudo ligado.</summary>
    public string[] Disabled { get; set; } = [];

    public bool IsDisabled(string module) => Disabled.Contains(module, StringComparer.OrdinalIgnoreCase);

    public bool IsValid(out IReadOnlyList<string> unknown)
    {
        unknown = Disabled.Where(m => !AppModules.FeaturesByModule.ContainsKey(m)).ToList();
        return unknown.Count == 0;
    }
}
