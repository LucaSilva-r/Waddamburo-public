namespace Waddamburo.Game.Flow;

/// <summary>
/// The scene a screen asks for by the games' numbers (1 song select, 3 the reward shop...); the frontend's routes say
/// which scene each is.
/// </summary>
public readonly record struct LumenSceneRequest(int SceneNumber, int Argument1, int Argument2);
