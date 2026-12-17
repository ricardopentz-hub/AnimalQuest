using UnityEngine;

public class AnimalCreature : MonoBehaviour
{
    public string AnimalName { get; private set; }
    public string Species { get; private set; }
    public int MaxHealth { get; private set; }

    public void Initialize(string animalName, string species, int maxHealth)
    {
        AnimalName = animalName;
        Species = species;
        MaxHealth = maxHealth;
    }
}
