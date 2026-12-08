namespace Renmei.Domain.Learning;

public static class ReviewQuality
{
    public const int Min = 0;
    public const int Max = 5;
    public const int RecallThreshold = 3;

    public const int ButtonForgot = 1;
    public const int ButtonHard = 3;
    public const int ButtonGood = 4;
    public const int ButtonEasy = 5;

    public const double DefaultEaseFactor = 2.5;
    public const double MinEaseFactor = 1.3;

    public const int FirstRecallIntervalDays = 1;
    public const int SecondRecallIntervalDays = 6;
    public const int LapseIntervalDays = 1;
    public const int MaxIntervalDays = 36_500;

    public const int MasteredMinIntervalDays = 21;
    public const int MasteredMinRepetitions = 3;
    public const int LeechLapseThreshold = 8;

    public static bool IsValid(int quality) => quality is >= Min and <= Max;

    public static bool IsRecall(int quality) => quality >= RecallThreshold;

    public static double CalculateNextEaseFactor(double currentEaseFactor, int rating)
    {
        if (double.IsNaN(currentEaseFactor) || double.IsInfinity(currentEaseFactor) || currentEaseFactor < MinEaseFactor)
        {
            throw new ArgumentOutOfRangeException(nameof(currentEaseFactor), $"EaseFactor must be at least {MinEaseFactor}.");
        }

        if (!IsValid(rating))
        {
            throw new ArgumentOutOfRangeException(nameof(rating), $"Rating must be between {Min} and {Max}.");
        }

        var diff = Max - rating;
        var delta = 0.1 - diff * (0.08 + diff * 0.02);
        var updated = Math.Round(currentEaseFactor + delta, 4, MidpointRounding.AwayFromZero);

        return Math.Max(MinEaseFactor, updated);
    }
}
