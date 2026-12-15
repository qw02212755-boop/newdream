namespace WloEngine.Domain;

public record StatSummary(string Code, double Mean, int Minimum, int Maximum, double Deviation,
    double Share, SortedDictionary<int, int> Distribution);

public record GrowthSimulation(CharacterInstance First, StatSummary[] Statistics, int Count)
{
    public static GrowthSimulation Run(GrowthPlan plan, int target, int seed, int count, CancellationToken token)
    {
        if (count is not (1 or 100 or 1000 or 10000) || target < plan.Start || target > plan.Costs.Length + 1)
            throw new InvalidDataException("模擬次數或目標等級無效。");
        if ((long)count * (target - plan.Start) * Math.Max(1, plan.Points) * plan.Codes.Length > 50000000)
            throw new InvalidDataException("模擬運算量超過五千萬，請降低次數或目標等級。");
        long xp = plan.Costs.Skip(plan.Start - 1).Take(target - plan.Start).Sum();
        var distributions = plan.Codes.Select(_ => new SortedDictionary<int, int>()).ToArray();
        var first = plan.Spawn(seed);
        for (int run = 0; run < count; run++)
        {
            token.ThrowIfCancellationRequested();
            var instance = run == 0 ? first : plan.Spawn(unchecked(seed + run));
            instance.Advance(xp, run == 0, token);
            for (int i = 0; i < distributions.Length; i++)
            {
                var map = distributions[i];
                int value = instance.Value(i);
                map[value] = map.GetValueOrDefault(value) + 1;
            }
        }
        var means = distributions.Select(map => map.Sum(p => (double)p.Key * p.Value) / count).ToArray();
        var total = means.Select((x, i) => x - plan.Initial[i]).Sum();
        return new(first, distributions.Select((map, i) => new StatSummary(plan.Codes[i], means[i],
            map.First().Key, map.Last().Key,
            Math.Sqrt(map.Sum(p => Math.Pow(p.Key - means[i], 2) * p.Value) / count),
            total == 0 ? 0 : (means[i] - plan.Initial[i]) / total, map)).ToArray(), count);
    }
}
