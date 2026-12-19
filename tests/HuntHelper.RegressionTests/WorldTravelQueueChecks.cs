using HuntHelper.Utilities;

internal static class WorldTravelQueueChecks
{
    public static readonly (string Name, Action Run)[] Tests =
    [
        ("Same-world next S station reports zero-wait immediate transfer", SameWorldImmediate),
        ("Pre-queue AI scales with crowd, 3-minute post-kill peak, Beijing prime time and CN DC heat", MonotonicCrowdPeakAndTime),
        ("Live queue EWMA tracks batch releases and self-calibrates after real world arrivals", LiveQueueBatchEwmaAndLearning),
    ];

    private static void SameWorldImmediate()
    {
        var model = new WorldTravelQueueModel([]);
        var utc = new DateTime(2026, 12, 19, 13, 0, 0, DateTimeKind.Utc); // 21:00 Beijing
        var est = model.Estimate(default, 1177, "海猫茶屋", 1177, "海猫茶屋", 85, 10_000, utc);
        if (!est.Available || est.Level != WorldTravelQueueLevel.SameWorld || est.EstimatedSeconds != 0 ||
            !est.ChipText.Contains("免排队"))
            throw new Exception($"Unexpected same-world estimate: {est}");
    }

    private static void MonotonicCrowdPeakAndTime()
    {
        var model = new WorldTravelQueueModel([]);
        var dawnUtc = new DateTime(2026, 12, 18, 20, 0, 0, DateTimeKind.Utc);  // 04:00 Beijing Saturday
        var primeUtc = new DateTime(2026, 12, 19, 13, 0, 0, DateTimeKind.Utc); // 21:00 Beijing Saturday

        var quiet = model.Estimate(default, 1177, "海猫茶屋", 1180, "太阳海岸", 2, 1_000, dawnUtc);
        var primeChocobo = model.Estimate(default, 1177, "海猫茶屋", 1042, "拉诺西亚", 2, 1_000, primeUtc);
        if (primeChocobo.EstimatedSeconds <= quiet.EstimatedSeconds)
            throw new Exception($"Expected prime-time Chocobo ({primeChocobo.EstimatedSeconds}s) > dawn Doudouchai ({quiet.EstimatedSeconds}s)");

        // Simulate 95 players gathered at an S-rank kill, then dropping to 3 players 20 seconds later at the aetheryte.
        model.RecordCrowd(95, 10_000);
        model.RecordCrowd(3, 30_000);
        var afterKill = model.Estimate(default, 1177, "海猫茶屋", 1042, "拉诺西亚", 3, 30_000, primeUtc);
        var (_, peak, _) = model.GetCrowdMetrics(3, 30_000);
        if (afterKill.EstimatedSeconds < 90 || afterKill.Level != WorldTravelQueueLevel.Busy || peak != 95)
            throw new Exception($"Post-kill crowd peak was not preserved: {afterKill.EstimatedSeconds}s / {afterKill.Level} / peak={peak}");
        if (afterKill.Tooltip.Contains("车头建议") || afterKill.Tooltip.Contains("依据：") || afterKill.Tooltip.Contains("自学习校准"))
            throw new Exception($"Trimmed tooltip lines must not appear: {afterKill.Tooltip}");

        // After > 3 minutes the stale peak expires and returns to quiet baseline.
        var expired = model.Estimate(default, 1177, "海猫茶屋", 1042, "拉诺西亚", 3, 220_000, primeUtc);
        if (expired.EstimatedSeconds >= afterKill.EstimatedSeconds)
            throw new Exception($"Peak did not decay after 3 minutes: {expired.EstimatedSeconds}s vs {afterKill.EstimatedSeconds}s");
    }

    private static void LiveQueueBatchEwmaAndLearning()
    {
        var samples = new List<WorldTravelQueueSample>();
        var model = new WorldTravelQueueModel(samples);
        var utc = new DateTime(2026, 12, 19, 13, 0, 0, DateTimeKind.Utc);

        model.RecordCrowd(45, 0);
        var beforeLearning = model.Estimate(default, 1177, "海猫茶屋", 1106, "静语庄园", 45, 5_000, utc);

        // Enter queue at position #60, then release in 20-player batches every 12 seconds (~1.67 players/sec).
        var q0 = new WorldTravelLiveState(true, false, 1106, "静语庄园", 60, 0, 0);
        model.UpdateLiveState(q0, 1177, "海猫茶屋", 45, 10_000, utc, out _);
        var q1 = new WorldTravelLiveState(true, false, 1106, "静语庄园", 40, 12, 0);
        model.UpdateLiveState(q1, 1177, "海猫茶屋", 45, 22_000, utc, out _);
        var mid = model.Estimate(q1, 1177, "海猫茶屋", 1106, "静语庄园", 45, 22_000, utc);
        if (mid.Level != WorldTravelQueueLevel.Queuing || !mid.ChipText.Contains("#40") || mid.QueueProgress <= 0.25f)
            throw new Exception($"Live queue estimate mismatch: {mid}");

        var ready = new WorldTravelLiveState(true, true, 1106, "静语庄园", 0, 36, 0);
        model.UpdateLiveState(ready, 1177, "海猫茶屋", 45, 46_000, utc, out _);
        var readyEst = model.Estimate(ready, 1177, "海猫茶屋", 1106, "静语庄园", 45, 46_000, utc);
        if (readyEst.Level != WorldTravelQueueLevel.Ready || readyEst.QueueProgress < 0.99f)
            throw new Exception($"Ready queue state mismatch: {readyEst}");

        // Queue ends and player lands on destination world 1106 after 42 seconds.
        model.UpdateLiveState(default, 1177, "海猫茶屋", 10, 48_000, utc, out var pending);
        if (pending != null || samples.Count != 0) throw new Exception("Should wait for arrival confirmation before learning");
        var saved = model.UpdateLiveState(default, 1106, "静语庄园", 10, 52_000, utc, out var learned);
        if (!saved || learned == null || samples.Count != 1 || learned.ActualSeconds != 42 || learned.DestinationWorldId != 1106)
            throw new Exception($"Arrival sample not learned properly: saved={saved} count={samples.Count} sec={learned?.ActualSeconds}");

        // Add several consistent slower real samples (180s at crowd=45) and confirm prediction calibrates upward.
        for (var i = 0; i < 6; i++)
        {
            samples.Add(new WorldTravelQueueSample
            {
                TimestampUtc = utc.AddMinutes(-i * 10),
                SourceWorldId = 1177,
                DestinationWorldId = 1106,
                DestinationWorldName = "静语庄园",
                DestinationGroup = "猫小胖",
                BeijingHour = 21,
                IsWeekend = true,
                CrowdScore = 45,
                InitialQueuePosition = 90,
                ActualSeconds = 180,
            });
        }
        var afterLearning = model.Estimate(default, 1177, "海猫茶屋", 1106, "静语庄园", 45, 60_000, utc);
        if (afterLearning.EstimatedSeconds <= beforeLearning.EstimatedSeconds + 20 || afterLearning.SampleCount != 7)
            throw new Exception($"Self-learning calibration did not shift estimate: before={beforeLearning.EstimatedSeconds}s after={afterLearning.EstimatedSeconds}s");

        model.ClearSamples();
        if (model.SampleCount != 0) throw new Exception("ClearSamples failed");
    }
}
