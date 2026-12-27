using System.Windows.Media.Imaging;

namespace TaskbarBeat.Models;

public enum RepeatModeState
{
    None,
    All,
    One
}

public sealed record MediaSessionInfo(
    bool HasSession,
    string SourceAppId,
    string SourceDisplayName,
    string Title,
    string Artist,
    string AlbumTitle,
    bool IsPlaying,
    BitmapSource? Thumbnail,
    TimeSpan Position,
    TimeSpan StartTime,
    TimeSpan EndTime,
    DateTimeOffset LastUpdatedTime,
    double PlaybackRate,
    bool CanSeek,
    bool CanSkipPrevious,
    bool CanSkipNext,
    bool CanPlayPause,
    bool? IsShuffleActive,
    bool CanShuffle,
    RepeatModeState RepeatMode,
    bool CanRepeat,
    IReadOnlyList<string> AvailableSources,
    int ActiveSessionIndex)
{
    public static MediaSessionInfo Empty { get; } = new(
        HasSession: false,
        SourceAppId: string.Empty,
        SourceDisplayName: string.Empty,
        Title: string.Empty,
        Artist: string.Empty,
        AlbumTitle: string.Empty,
        IsPlaying: false,
        Thumbnail: null,
        Position: TimeSpan.Zero,
        StartTime: TimeSpan.Zero,
        EndTime: TimeSpan.Zero,
        LastUpdatedTime: DateTimeOffset.UtcNow,
        PlaybackRate: 1.0,
        CanSeek: false,
        CanSkipPrevious: false,
        CanSkipNext: false,
        CanPlayPause: false,
        IsShuffleActive: null,
        CanShuffle: false,
        RepeatMode: RepeatModeState.None,
        CanRepeat: false,
        AvailableSources: Array.Empty<string>(),
        ActiveSessionIndex: -1);

    public int SessionCount => AvailableSources.Count;
    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);
    public bool HasValidTimeline => EndTime > StartTime;
}
