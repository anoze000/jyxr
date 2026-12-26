namespace Game.Core.Definitions;

/// <summary>Only the two existing training hosts; the practice key belongs to the activity.</summary>
public sealed record TrainingGrowth
{
    public TrainingGrowth(string exercise, string recipient, string increment, string full)
    {
        if (exercise is not ("qinggong" or "dianxue") || recipient is not ("hero" or "leader") ||
            increment is not ("clip" or "threshold") || full is not ("clear" or "keep" or "accumulate"))
            throw new ArgumentException("训练参数须为 qinggong/dianxue、hero/leader、clip/threshold、clear/keep/accumulate。");
        Exercise = exercise;
        Leader = recipient == "leader";
        Clip = increment == "clip";
        AtLimit = full;
    }

    public string Exercise { get; }
    public bool Leader { get; }
    public bool Clip { get; }
    public string AtLimit { get; }
}
