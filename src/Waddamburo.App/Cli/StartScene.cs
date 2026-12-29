

namespace Waddamburo.App.Cli;

internal enum StartScene
{
    Boot,
    Attract,
    Entry,
    SongSelect,
    SongSelect2P,
    AiSongSelect,
    DaniSelect,
    ResultFail,
    ResultAlmost,
    ResultClear,
    DaniResultFail,
    DaniResultClear,
    DaniGameOver,
    RewardGameOver,
    RewardShop,
    RewardShop2P,
    Retry,
    GameOver,
    WaiwaiResult,
    AiRemind,
    AiRankUp,
    AiReward,
    Tutorial,
    WaiwaiTutorial,
    AiTutorial,
    AiStory,
    Online,
}

internal static class StartSceneParser
{
    public static StartScene Parse(string? value) => value switch
    {
        null or "boot" => StartScene.Boot,
        "attract" => StartScene.Attract,
        "entry" => StartScene.Entry,
        "song-select" => StartScene.SongSelect,
        "song-select-2p" => StartScene.SongSelect2P,
        "ai-song-select" => StartScene.AiSongSelect,
        "dani-select" => StartScene.DaniSelect,
        "result-fail" => StartScene.ResultFail,
        "result-almost" => StartScene.ResultAlmost,
        "result-clear" => StartScene.ResultClear,
        "dani-result-fail" => StartScene.DaniResultFail,
        "dani-result-clear" => StartScene.DaniResultClear,
        "dani-gameover" => StartScene.DaniGameOver,
        "reward-gameover" => StartScene.RewardGameOver,
        "reward-shop" => StartScene.RewardShop,
        "reward-shop-2p" => StartScene.RewardShop2P,
        "retry" => StartScene.Retry,
        "gameover" => StartScene.GameOver,
        "waiwai-result" => StartScene.WaiwaiResult,
        "ai-remind" => StartScene.AiRemind,
        "ai-rankup" => StartScene.AiRankUp,
        "ai-reward" => StartScene.AiReward,
        "tutorial" => StartScene.Tutorial,
        "waiwai-tutorial" => StartScene.WaiwaiTutorial,
        "ai-tutorial" => StartScene.AiTutorial,
        "ai-story" => StartScene.AiStory,
        "online" => StartScene.Online,
        _ => throw new ArgumentException(
            "--start-scene must be boot, attract, entry, song-select, song-select-2p, ai-song-select, dani-select, result-fail, result-almost, dani-result-fail, dani-result-clear, dani-gameover, reward-gameover, result-clear, retry, gameover, waiwai-result, ai-remind, ai-rankup, ai-reward, or online."),
    };
}
