using BuergerbusAPI.Services;

namespace BuergerbusAPI.Tests.Seed;

internal sealed record TestAccount(string Key, string Name, string InitiativeKey, string[] Roles, bool Active = true)
{
    public string Email => $"{Key}@example.invalid";
}

// Synthetic accounts only. They exist in the throwaway test database and nowhere else.
internal static class TestAccounts
{
    internal const string InitiativeA = "A";
    internal const string InitiativeB = "B";

    internal static readonly TestAccount AdminA = new("admin.a", "Test Admin A", InitiativeA, [AuthUtils.AdminRole]);
    internal static readonly TestAccount DisponentA = new("disponent.a", "Test Disponent A", InitiativeA, [AuthUtils.DisponentRole]);
    internal static readonly TestAccount FahrerA = new("fahrer.a", "Test Fahrer A", InitiativeA, [AuthUtils.FahrerRole]);
    internal static readonly TestAccount GastA = new("gast.a", "Test Gast A", InitiativeA, [AuthUtils.GastRole]);
    internal static readonly TestAccount DisponentB = new("disponent.b", "Test Disponent B", InitiativeB, [AuthUtils.DisponentRole]);
    internal static readonly TestAccount FahrerB = new("fahrer.b", "Test Fahrer B", InitiativeB, [AuthUtils.FahrerRole]);
    internal static readonly TestAccount GastB = new("gast.b", "Test Gast B", InitiativeB, [AuthUtils.GastRole]);
    internal static readonly TestAccount InaktivA = new("inaktiv.a", "Test Inaktiv A", InitiativeA, [AuthUtils.DisponentRole], Active: false);
    internal static readonly TestAccount DisponentFahrerA = new("disponent-fahrer.a", "Test Disponent Fahrer A", InitiativeA, [AuthUtils.DisponentRole, AuthUtils.FahrerRole]);
    internal static readonly TestAccount DisponentGastA = new("disponent-gast.a", "Test Disponent Gast A", InitiativeA, [AuthUtils.DisponentRole, AuthUtils.GastRole]);

    internal static readonly IReadOnlyList<TestAccount> All =
    [
        AdminA, DisponentA, FahrerA, GastA, DisponentB, FahrerB, GastB, InaktivA, DisponentFahrerA, DisponentGastA
    ];

    internal static TestAccount ByKey(string key) => All.Single(account => account.Key == key);
}
