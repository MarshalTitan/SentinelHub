namespace SentinelHub.DeathRecaps;
public static class DeathPreview
{
    public static DeathRecord Create(bool pvp = true)
    {
        var now = DateTimeOffset.UtcNow;
        ThreatActor[] actors = [new(1, "Example enemy A", 32, "DRK", "Synthetic"), new(2, "Example enemy B", 22, "DRG", "Synthetic"),
            new(3, "Example enemy C", 22, "DRG", "Synthetic"), new(4, "Example enemy D", 31, "MCH", "Synthetic"), new(5, "Example enemy E", 24, "WHM", "Synthetic")];
        var threat = pvp ? new ThreatDeath(Guid.NewGuid(), 0, 0, now, now.AddMilliseconds(-90), now.AddSeconds(-15),
            [new(now.AddSeconds(-15), actors[..2]), new(now.AddSeconds(-5), actors)], "Frontline — synthetic") : null;
        var rampart = new RecapStatus(1191, "Rampart", 0) { Role = StatusRole.Mitigation, Origin = "Self" };
        var barrier = new RecapStatus(297, "Galvanize", 0) { Role = StatusRole.Shield, Origin = "Example healer" };
        var vulnerability = new RecapStatus(638, "Vulnerability Up", 2) { Role = StatusRole.Vulnerability };
        var poison = new RecapStatus(18, "Poison", 0) { Role = StatusRole.PeriodicDamage };
        RecapEvent Hp(double ago, int order, uint hp, byte shield, params RecapStatus[] statuses) =>
            new(now.AddSeconds(-ago), order, RecapEventKind.Vitals, "", 0, 0, hp == 0 ? "Death observed" : "HP sample",
                null, hp, 90000, shield, statuses, "Synthetic") { StatusSample = true };
        return new(Guid.NewGuid(), now, 0, pvp ? "Frontline preview" : "PvE duty preview", "Example player", 19, true, pvp,
            [Hp(9, 1, 62000, 10, barrier), Hp(7, 2, 62000, 10, barrier, rampart),
             Hp(5.25, 3, 62000, 10, barrier, rampart),
             new(now.AddSeconds(-5), 4, RecapEventKind.Damage, "Example source", pvp ? 32u : 0u, 31, "Heavy Swing", 42000, null, null, null, [], "Synthetic", pvp) { SourceToken = 1 },
             Hp(4.9, 5, 29000, 0, rampart, vulnerability), Hp(2.2, 6, 29000, 0, rampart, vulnerability, poison),
             new(now.AddSeconds(-2), 7, RecapEventKind.Healing, "Example healer", 24, 135, "Cure II", 8000, null, null, null, [], "Synthetic", true) { SourceToken = 2 },
             Hp(1.9, 8, 37000, 0, rampart, vulnerability, poison), Hp(.125, 9, 37000, 0, rampart, vulnerability, poison),
             Hp(0, 10, 0, 0)],
            null, threat, "SYNTHETIC PREVIEW — not captured gameplay; never saved to history.", true);
    }
}
