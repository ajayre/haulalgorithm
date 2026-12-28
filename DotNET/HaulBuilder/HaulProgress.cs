namespace HaulBuilder
{
    /// <summary>How far a run has got, and what it is doing now.</summary>
    /// <param name="Share">Share of the whole run that is done, from 0 to 1. It never goes down.</param>
    /// <param name="Doing">What is being worked on now, in words for the user.</param>
    public readonly record struct HaulProgress(Double Share, String Doing);
}
