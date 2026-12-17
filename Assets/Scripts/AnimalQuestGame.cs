using System.Collections.Generic;
using UnityEngine;

public class AnimalQuestGame : MonoBehaviour
{
    private const string LocalCollectionKey = "AnimalQuest.LocalCollection";
    private const int LevelCount = 24;
    private const string LocalLevelKey = "AnimalQuest.CurrentLevel";
    private static readonly string[] LevelNames =
    {
        "Fernwood Trail", "Mossy Hollow", "Silver Birch", "Wildflower Downs",
        "Golden Grove", "Amber Path", "Acorn Ridge", "Crimson Canopy",
        "Sunstone Dunes", "Oasis Run", "Redrock Pass", "Saffron Basin",
        "Frostleaf Woods", "Bluebell Snowfield", "Iceglass Lake", "Aurora Vale",
        "Coral Coast", "Tidepool Point", "Seagrass Bay", "Pearl Shore",
        "Moonlit Marsh", "Starfall Garden", "Cloudberry Heights", "Starlight Glade"
    };
    private static readonly string[] LayoutNames =
    {
        "Winding trail", "Crossroads", "Zigzag climb",
        "Scattered isles", "Curved path", "Split trail"
    };
    private static readonly string[] AnimalNames = { "Pipkit", "Mossback", "Skydot" };
    private static readonly string[] SpeciesNames = { "Forest mouse", "Young tortoise", "Meadow bird" };
    private static readonly string[] SkinNames = { "Fern", "Copper", "Dune", "Frost", "Tide", "Moon" };
    private static readonly float[] RegionHues = { 0.31f, 0.08f, 0.10f, 0.57f, 0.49f, 0.75f };

    private enum GameMode
    {
        Exploring,
        Battle,
        LevelComplete,
        GameComplete
    }

    private readonly List<AnimalCreature> wildAnimals = new List<AnimalCreature>();
    private readonly List<string> collection = new List<string>();
    private readonly List<Material> levelMaterials = new List<Material>();
    private AnimalCreature target;
    private PlayerController player;
    private Renderer playerRenderer;
    private GameObject levelRoot;
    private GameMode mode;
    private string message = "Find a wild animal and press E to meet it.";
    private int playerHealth = 30;
    private int maxPlayerHealth = 30;
    private int animalHealth;
    private int animalMaxHealth;
    private int animalTrust;
    private int currentLevel;

    public bool IsExploring
    {
        get { return mode == GameMode.Exploring; }
    }

    public int CurrentLevel
    {
        get { return currentLevel + 1; }
    }

    public void Initialize()
    {
        LoadLocalCollection();
        InitializeLevelMode();
    }

    private void LoadLocalCollection()
    {
        string saved = PlayerPrefs.GetString(LocalCollectionKey, "");
        foreach (string animalName in saved.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries))
        {
            if (!collection.Contains(animalName))
            {
                collection.Add(animalName);
            }
        }
    }

    private void SaveLocalCollection()
    {
        PlayerPrefs.SetString(LocalCollectionKey, string.Join("\n", collection.ToArray()));
        PlayerPrefs.SetInt(LocalLevelKey, currentLevel + 1);
        PlayerPrefs.Save();
    }

    private void InitializeLevelMode()
    {
        RenderSettings.ambientLight = new Color(0.75f, 0.78f, 0.7f);
        if (FindObjectOfType<Light>() == null)
        {
            GameObject lightObject = new GameObject("Meadow sunlight");
            Light sunlight = lightObject.AddComponent<Light>();
            sunlight.type = LightType.Directional;
            sunlight.intensity = 1.1f;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        GameObject playerObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        playerObject.name = "Explorer";
        playerObject.transform.position = new Vector3(0f, 0.95f, -10f);
        playerRenderer = playerObject.GetComponent<Renderer>();
        playerRenderer.sharedMaterial = CreateMaterial("Explorer outfit", Color.white);
        player = playerObject.AddComponent<PlayerController>();
        player.Initialize(this);

        Camera camera = Camera.main;
        if (camera == null)
        {
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            camera = cameraObject.AddComponent<Camera>();
        }

        camera.transform.position = new Vector3(0f, 11f, -18f);
        camera.transform.rotation = Quaternion.Euler(38f, 0f, 0f);
        camera.fieldOfView = 60f;
        CameraFollow cameraFollow = camera.GetComponent<CameraFollow>();
        if (cameraFollow == null)
        {
            cameraFollow = camera.gameObject.AddComponent<CameraFollow>();
        }
        cameraFollow.Initialize(player.transform);

        LoadLevel(Mathf.Clamp(PlayerPrefs.GetInt(LocalLevelKey, 1), 1, LevelCount) - 1);
    }

    private void LoadLevel(int level)
    {
        if (levelRoot != null)
        {
            Destroy(levelRoot);
        }
        foreach (Material material in levelMaterials)
        {
            Destroy(material);
        }
        levelMaterials.Clear();
        wildAnimals.Clear();
        target = null;
        currentLevel = level;

        int region = level / 4;
        int variation = level % 4;
        float hue = Mathf.Repeat(RegionHues[region] + variation * 0.025f, 1f);
        Color groundColor = Color.HSVToRGB(hue, 0.38f, 0.53f + variation * 0.025f);
        Color pathColor = Color.HSVToRGB(Mathf.Repeat(hue + 0.09f, 1f), 0.32f, 0.78f);
        Color barkColor = Color.HSVToRGB(Mathf.Repeat(hue + 0.08f, 1f), 0.62f, 0.3f);
        Color foliageColor = Color.HSVToRGB(Mathf.Repeat(hue + 0.12f, 1f), 0.58f, 0.43f);
        RenderSettings.ambientLight = Color.Lerp(Color.white, groundColor, 0.3f);

        levelRoot = new GameObject("Level " + (level + 1).ToString("00") + " - " + LevelNames[level]);
        Material ground = CreateTrackedMaterial("Ground", groundColor);
        Material path = CreateTrackedMaterial("Path", pathColor);
        Material bark = CreateTrackedMaterial("Bark", barkColor);
        Material foliage = CreateTrackedMaterial("Foliage", foliageColor);
        CreateLevelBlock("Meadow", new Vector3(0f, -0.3f, 5f), new Vector3(30f, 0.5f, 36f), ground);

        BuildLevelLayout(level % LayoutNames.Length, path, level);
        List<Vector3> animalPositions = GetLevelAnimalPositions(level);
        AddLevelDecorations(level, bark, foliage, animalPositions);
        for (int i = 0; i < AnimalNames.Length; i++)
        {
            float animalHue = Mathf.Repeat(hue + 0.22f + i * 0.21f, 1f);
            Color coat = Color.HSVToRGB(animalHue, 0.58f, 0.9f);
            Color markings = Color.HSVToRGB(Mathf.Repeat(animalHue + 0.1f, 1f), 0.24f, 0.98f);
            string skinName = AnimalNames[i] + " (" + SkinNames[region] + " " + (variation + 1) + ")";
            AddLevelAnimal(skinName, SpeciesNames[i], animalPositions[i], coat, markings, 18 + i * 3);
        }

        player.transform.position = new Vector3(0f, 0.95f, -10f);
        playerRenderer.sharedMaterial.color = Color.HSVToRGB(Mathf.Repeat(hue + 0.55f, 1f), 0.65f, 0.92f);
        mode = GameMode.Exploring;
        message = "Meet all three animals to complete this level.";
    }

    private Material CreateTrackedMaterial(string name, Color color)
    {
        Material material = CreateMaterial(name, color);
        levelMaterials.Add(material);
        return material;
    }

    private void BuildLevelLayout(int layout, Material path, int level)
    {
        if (layout == 0)
        {
            for (int i = 0; i < 9; i++)
            {
                float phase = i * 0.62f + level * 0.37f;
                CreateLevelPath("Winding trail", new Vector3(Mathf.Sin(phase) * 3.5f, 0.02f, -10f + i * 3.75f),
                    new Vector3(3.4f, 0.08f, 4.4f), Mathf.Cos(phase) * 24f, path);
            }
        }
        else if (layout == 1)
        {
            CreateLevelPath("Crossroads east-west", new Vector3(0f, 0.02f, 4f), new Vector3(26f, 0.08f, 3f), 0f, path);
            CreateLevelPath("Crossroads north", new Vector3(-6f, 0.02f, 8f), new Vector3(3f, 0.08f, 18f), 0f, path);
            CreateLevelPath("Crossroads south", new Vector3(6f, 0.02f, -4f), new Vector3(3f, 0.08f, 13f), 0f, path);
        }
        else if (layout == 2)
        {
            for (int i = 0; i < 8; i++)
            {
                float x = (i % 2 == 0 ? -4f : 4f) + Mathf.Sin(level * 0.4f) * 1.5f;
                CreateLevelPath("Zigzag climb", new Vector3(x, 0.02f, -10f + i * 4.2f),
                    new Vector3(3.5f, 0.08f, 6f), i % 2 == 0 ? 32f : -32f, path);
            }
        }
        else if (layout == 3)
        {
            CreateLevelPath("Isle crossing", new Vector3(0f, 0.02f, 4f), new Vector3(3f, 0.08f, 30f), 0f, path);
            CreateLevelPath("Isle crossing", new Vector3(0f, 0.02f, 4f), new Vector3(24f, 0.08f, 3f), 0f, path);
            for (int x = -1; x <= 1; x++)
            {
                for (int z = -1; z <= 2; z++)
                {
                    CreateLevelSphere("Meadow isle", new Vector3(x * 6f, 0.02f, z * 6f),
                        new Vector3(2.4f, 0.2f, 2.4f), path);
                }
            }
        }
        else if (layout == 4)
        {
            for (int i = 0; i < 16; i++)
            {
                float angle = i * 22.5f + level * 7f;
                float radians = angle * Mathf.Deg2Rad;
                CreateLevelPath("Curved path", new Vector3(Mathf.Sin(radians) * 6.5f, 0.02f, 5f + Mathf.Cos(radians) * 9f),
                    new Vector3(3.5f, 0.08f, 4f), angle, path);
            }
        }
        else
        {
            CreateLevelPath("Split trail center", new Vector3(0f, 0.02f, 4f), new Vector3(4f, 0.08f, 31f), 0f, path);
            for (int i = 0; i < 4; i++)
            {
                float z = -6f + i * 8f;
                CreateLevelPath("Split trail branch", new Vector3(-6f, 0.02f, z), new Vector3(10f, 0.08f, 2.5f), 0f, path);
                CreateLevelPath("Split trail branch", new Vector3(6f, 0.02f, z + 3f), new Vector3(10f, 0.08f, 2.5f), 0f, path);
            }
        }
    }

    private List<Vector3> GetLevelAnimalPositions(int level)
    {
        System.Random random = new System.Random((level + 1) * 7919);
        List<Vector3> positions = new List<Vector3>();
        int attempts = 0;
        while (positions.Count < AnimalNames.Length && attempts < 100)
        {
            attempts++;
            Vector3 candidate = new Vector3(random.Next(-10, 11), 0.55f, random.Next(-3, 19));
            if (Vector3.Distance(candidate, new Vector3(0f, 0.55f, -10f)) < 6f)
            {
                continue;
            }

            if (!positions.Exists(position => Vector3.Distance(candidate, position) < 5f))
            {
                positions.Add(candidate);
            }
        }

        Vector3[] fallbacks = { new Vector3(5f, 0.55f, 3f), new Vector3(-5f, 0.55f, 8f), new Vector3(4f, 0.55f, 14f) };
        for (int i = positions.Count; i < AnimalNames.Length; i++)
        {
            positions.Add(fallbacks[i]);
        }
        return positions;
    }

    private void AddLevelDecorations(int level, Material bark, Material foliage, List<Vector3> animalPositions)
    {
        System.Random random = new System.Random((level + 1) * 104729);
        for (int i = 0; i < 20; i++)
        {
            Vector3 position = new Vector3(random.Next(-13, 14), 0f, random.Next(-11, 22));
            if (Vector3.Distance(position, new Vector3(0f, 0f, -10f)) < 4f ||
                animalPositions.Exists(animal => Vector3.Distance(position, animal) < 2.8f))
            {
                continue;
            }

            if (level / 4 == 2 || i % 3 == 0)
            {
                CreateLevelSphere("Level rock", position + Vector3.up * 0.45f,
                    new Vector3(1.3f, 0.9f, 1.1f), bark);
            }
            else
            {
                CreateLevelBlock("Tree trunk", position + Vector3.up, new Vector3(0.6f, 2f, 0.6f), bark);
                CreateLevelSphere("Tree crown", position + Vector3.up * 2.5f, Vector3.one * 2.3f, foliage);
            }
        }
    }

    private GameObject CreateLevelBlock(string name, Vector3 position, Vector3 scale, Material material)
    {
        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.name = name;
        block.transform.SetParent(levelRoot.transform, true);
        block.transform.position = position;
        block.transform.localScale = scale;
        block.GetComponent<Renderer>().sharedMaterial = material;
        return block;
    }

    private GameObject CreateLevelSphere(string name, Vector3 position, Vector3 scale, Material material)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = name;
        sphere.transform.SetParent(levelRoot.transform, true);
        sphere.transform.position = position;
        sphere.transform.localScale = scale;
        sphere.GetComponent<Renderer>().sharedMaterial = material;
        Destroy(sphere.GetComponent<Collider>());
        return sphere;
    }

    private void CreateLevelPath(string name, Vector3 position, Vector3 scale, float angle, Material material)
    {
        CreateLevelBlock(name, position, scale, material).transform.rotation = Quaternion.Euler(0f, angle, 0f);
    }

    private void AddLevelAnimal(string animalName, string species, Vector3 position, Color color, Color markings, int health)
    {
        GameObject animalObject = new GameObject(animalName);
        animalObject.transform.SetParent(levelRoot.transform, true);
        animalObject.transform.position = position;
        Material coat = CreateTrackedMaterial(animalName + " coat", color);
        Material trim = CreateTrackedMaterial(animalName + " markings", markings);
        CreateAnimalPart(animalObject.transform, PrimitiveType.Sphere, "Body", new Vector3(0f, 0.08f, 0f), new Vector3(1f, 0.72f, 1.25f), coat);
        CreateAnimalPart(animalObject.transform, PrimitiveType.Sphere, "Head", new Vector3(0f, 0.25f, 0.58f), new Vector3(0.62f, 0.62f, 0.62f), coat);
        CreateAnimalPart(animalObject.transform, PrimitiveType.Sphere, "Left ear", new Vector3(-0.2f, 0.58f, 0.68f), new Vector3(0.18f, 0.42f, 0.18f), trim);
        CreateAnimalPart(animalObject.transform, PrimitiveType.Sphere, "Right ear", new Vector3(0.2f, 0.58f, 0.68f), new Vector3(0.18f, 0.42f, 0.18f), trim);

        AnimalCreature creature = animalObject.AddComponent<AnimalCreature>();
        creature.Initialize(animalName, species, health);
        wildAnimals.Add(creature);
    }

    private static void CreateAnimalPart(Transform parent, PrimitiveType type, string partName, Vector3 localPosition, Vector3 scale, Material material)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = partName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = scale;
        part.GetComponent<Renderer>().sharedMaterial = material;
        Collider collider = part.GetComponent<Collider>();
        if (collider != null)
        {
            Destroy(collider);
        }
    }

    private static Material CreateMaterial(string name, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        if (shader == null)
        {
            throw new System.InvalidOperationException("Animal Quest could not find a supported Unity material shader.");
        }

        Material material = new Material(shader);
        material.name = name;
        material.color = color;
        return material;
    }

    public void TryInteract()
    {
        if (mode != GameMode.Exploring)
        {
            return;
        }

        AnimalCreature nearest = FindNearestAnimal();
        if (nearest == null)
        {
            message = "No animal nearby. Get closer and press E.";
            return;
        }

        StartBattle(nearest);
    }

    public string GetNearbyAnimalHint()
    {
        AnimalCreature nearest = FindNearestAnimal();
        return nearest == null
            ? "Look for animal tracks in the meadow."
            : "Press E to meet " + nearest.AnimalName + ".";
    }

    private AnimalCreature FindNearestAnimal()
    {
        if (player == null)
        {
            return null;
        }

        AnimalCreature nearest = null;
        float nearestDistance = 2.5f;
        foreach (AnimalCreature animal in wildAnimals)
        {
            if (animal == null)
            {
                continue;
            }

            float distance = Vector3.Distance(player.transform.position, animal.transform.position);
            if (distance < nearestDistance)
            {
                nearest = animal;
                nearestDistance = distance;
            }
        }

        return nearest;
    }

    private void StartBattle(AnimalCreature animal)
    {
        target = animal;
        animalHealth = animal.MaxHealth;
        animalMaxHealth = animal.MaxHealth;
        animalTrust = 0;
        mode = GameMode.Battle;
        message = target.AnimalName + " is curious about you!";
    }

    public void MergeCloudProgress(int savedLevel, string[] savedCollection)
    {
        if (savedCollection != null)
        {
            foreach (string animalName in savedCollection)
            {
                if (!string.IsNullOrWhiteSpace(animalName) && !collection.Contains(animalName))
                {
                    collection.Add(animalName);
                }
            }
        }

        int nextLevel = Mathf.Clamp(savedLevel, 1, LevelCount) - 1;
        if (nextLevel > currentLevel)
        {
            LoadLevel(nextLevel);
        }

        SaveLocalCollection();
        if (player != null)
        {
            player.SaveProgress(collection, currentLevel + 1);
        }
    }

    private void PetAnimal()
    {
        int damage = Random.Range(6, 11);
        animalHealth = Mathf.Max(0, animalHealth - damage);
        if (animalHealth == 0)
        {
            FinishBattle(target.AnimalName + " had enough play and wandered back into the meadow.");
            return;
        }

        message = "You pet " + target.AnimalName + " gently. It has " + animalHealth + " energy left.";
        AnimalTurn();
    }

    private void OfferWater()
    {
        if (animalTrust < 2)
        {
            animalTrust++;
            message = target.AnimalName + " appreciates the fresh water. Trust increased!";
        }
        else
        {
            message = target.AnimalName + " seems refreshed and comfortable.";
        }

        AnimalTurn();
    }

    private void TryCapture()
    {
        if (animalHealth > animalMaxHealth * 0.45f)
        {
            message = target.AnimalName + " is still too lively. Play together a little more first.";
            AnimalTurn();
            return;
        }

        float captureChance = Mathf.Min(0.95f, 0.62f + animalTrust * 0.14f);
        if (Random.value <= captureChance)
        {
            string caughtName = target.AnimalName;
            collection.Add(caughtName);
            SaveLocalCollection();
            wildAnimals.Remove(target);
            Destroy(target.gameObject);
            FinishBattle(caughtName + " joined your collection!");
            player.SaveProgress(collection, currentLevel + 1);
            if (wildAnimals.Count == 0)
            {
                if (currentLevel == LevelCount - 1)
                {
                    mode = GameMode.GameComplete;
                    message = "You completed all 24 levels!";
                }
                else
                {
                    mode = GameMode.LevelComplete;
                    message = "Level " + (currentLevel + 1) + " complete! Your next habitat is ready.";
                }
            }
            return;
        }

        message = target.AnimalName + " isn't ready to join you yet.";
        AnimalTurn();
    }

    private void AnimalTurn()
    {
        if (mode != GameMode.Battle)
        {
            return;
        }

        int damage = Random.Range(2, 6);
        playerHealth = Mathf.Max(0, playerHealth - damage);
        if (playerHealth == 0)
        {
            playerHealth = maxPlayerHealth;
            FinishBattle("You took a rest and recovered. The animal returned to the meadow.");
            return;
        }

        message += " " + target.AnimalName + " bumped you gently for " + damage + " energy.";
    }

    private void FinishBattle(string result)
    {
        target = null;
        mode = GameMode.Exploring;
        message = result;
    }

    private void AdvanceLevel()
    {
        if (mode != GameMode.LevelComplete)
        {
            return;
        }

        LoadLevel(currentLevel + 1);
        SaveLocalCollection();
        player.SaveProgress(collection, currentLevel + 1);
    }

    private void RestartAdventure()
    {
        LoadLevel(0);
        SaveLocalCollection();
        player.SaveProgress(collection, 1);
    }

    private void OnGUI()
    {
        bool touchControls = Input.touchSupported;
        int fontSize = touchControls ? 20 : 16;
        GUI.skin.box.fontSize = fontSize;
        GUI.skin.label.fontSize = fontSize;
        GUI.skin.button.fontSize = fontSize;

        Rect safeArea = Screen.safeArea;
        float topMargin = touchControls ? Screen.height - safeArea.yMax + 16f : 16f;
        float infoWidth = touchControls ? Mathf.Min(460f, safeArea.width * 0.48f) : 360f;
        float infoHeight = touchControls ? 210f : 150f;
        GUILayout.BeginArea(new Rect(safeArea.xMin + 16f, topMargin, infoWidth, infoHeight), GUI.skin.box);
        GUILayout.Label("ANIMAL QUEST");
        GUILayout.Label("Level " + (currentLevel + 1) + " / " + LevelCount + "  •  " + LevelNames[currentLevel]);
        GUILayout.Label("Map: " + LayoutNames[currentLevel % LayoutNames.Length] + "  •  Animals left: " + wildAnimals.Count);
        GUILayout.Label("Energy " + playerHealth + " / " + maxPlayerHealth);
        GUILayout.Label("Friends found: " + collection.Count);
        GUILayout.Label(mode == GameMode.Exploring
            ? "Move: WASD / arrows   •   Meet: E"
            : mode == GameMode.Battle ? "Choose an animal-care action." : "");
        GUILayout.EndArea();

        float bottomPanelHeight = touchControls ? 220f : 160f;
        float bottomPanelMargin = touchControls ? 220f : 16f;
        float actionButtonHeight = touchControls ? 48f : 30f;
        GUILayout.BeginArea(
            new Rect(
                safeArea.xMin + 16f,
                Screen.height - safeArea.yMin - bottomPanelMargin - bottomPanelHeight,
                safeArea.width - 32f,
                bottomPanelHeight),
            GUI.skin.box);
        GUILayout.Label(message);
        if (mode == GameMode.Exploring)
        {
            GUILayout.Label(player == null ? "" : player.NearbyAnimalHint);
        }
        else if (mode == GameMode.LevelComplete)
        {
            if (GUILayout.Button("Enter level " + (currentLevel + 2), GUILayout.Height(actionButtonHeight)))
            {
                AdvanceLevel();
            }
        }
        else if (mode == GameMode.GameComplete)
        {
            if (GUILayout.Button("Play again", GUILayout.Height(actionButtonHeight)))
            {
                RestartAdventure();
            }
        }
        else if (target != null)
        {
            GUILayout.Label(target.AnimalName + "  •  " + target.Species + "  •  Energy " + animalHealth + " / " + animalMaxHealth + "  •  Trust " + animalTrust + " / 2");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Pet gently", GUILayout.Height(actionButtonHeight)))
            {
                PetAnimal();
            }

            if (GUILayout.Button("Offer water", GUILayout.Height(actionButtonHeight)))
            {
                OfferWater();
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Invite home", GUILayout.Height(actionButtonHeight)))
            {
                TryCapture();
            }

            if (GUILayout.Button("Go back", GUILayout.Height(actionButtonHeight)))
            {
                FinishBattle("You left " + target.AnimalName + " to its wandering.");
            }
            GUILayout.EndHorizontal();
        }
        GUILayout.EndArea();
    }
}
