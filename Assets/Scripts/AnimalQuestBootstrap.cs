using UnityEngine;

public static class AnimalQuestBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartGame()
    {
        if (Object.FindObjectOfType<AnimalQuestGame>() != null)
        {
            return;
        }

        GameObject gameObject = new GameObject("Animal Quest");
        gameObject.AddComponent<AnimalQuestGame>().Initialize();
    }
}
