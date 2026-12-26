namespace Game.Core.Abstractions;

public interface IRandomService
{
    double NextDouble();
    int NextInt(int minInclusive, int maxExclusive);
}
