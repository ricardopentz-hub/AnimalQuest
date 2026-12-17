using System.Collections.Generic;
using UnityEngine;

public class PlayerController : MonoBehaviour
{
    private AnimalQuestGame game;
    private MultiplayerClient multiplayer;
    private const float MoveSpeed = 5f;
    private const float JoystickRadius = 70f;
    private int joystickFingerId = -1;
    private Vector2 joystickDirection;
    private bool interactButtonPressed;
    public string NearbyAnimalHint { get; private set; }

    public void Initialize(AnimalQuestGame gameManager)
    {
        game = gameManager;
        multiplayer = gameObject.AddComponent<MultiplayerClient>();
        multiplayer.Initialize(game);
    }

    private void Update()
    {
        UpdateTouchJoystick();
        if (!game.IsExploring)
        {
            NearbyAnimalHint = "";
            interactButtonPressed = false;
            return;
        }

        Vector3 direction = Vector3.zero;
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow))
        {
            direction += Vector3.forward;
        }
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow))
        {
            direction += Vector3.back;
        }
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow))
        {
            direction += Vector3.left;
        }
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow))
        {
            direction += Vector3.right;
        }
        direction += new Vector3(joystickDirection.x, 0f, joystickDirection.y);

        if (direction.sqrMagnitude > 0f)
        {
            direction.Normalize();
            if (multiplayer != null && multiplayer.IsConnected)
            {
                multiplayer.SendMovement(direction, MoveSpeed, Time.deltaTime);
            }
            else
            {
                transform.position += direction * MoveSpeed * Time.deltaTime;
                transform.position = new Vector3(
                    Mathf.Clamp(transform.position.x, -13f, 13f),
                    0.95f,
                    Mathf.Clamp(transform.position.z, -11f, 21f));
            }
            transform.rotation = Quaternion.LookRotation(direction);
        }

        NearbyAnimalHint = game.GetNearbyAnimalHint();
        if (Input.GetKeyDown(KeyCode.E) || interactButtonPressed)
        {
            game.TryInteract();
        }
        interactButtonPressed = false;
    }

    private void UpdateTouchJoystick()
    {
        if (!Input.touchSupported)
        {
            return;
        }

        Rect safeArea = Screen.safeArea;
        Vector2 center = new Vector2(safeArea.xMin + 105f, safeArea.yMin + 105f);
        for (int i = 0; i < Input.touchCount; i++)
        {
            Touch touch = Input.GetTouch(i);
            if (joystickFingerId == -1 &&
                touch.phase == TouchPhase.Began &&
                Vector2.Distance(touch.position, center) <= JoystickRadius + 24f)
            {
                joystickFingerId = touch.fingerId;
            }

            if (touch.fingerId != joystickFingerId)
            {
                continue;
            }

            if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
            {
                joystickFingerId = -1;
                joystickDirection = Vector2.zero;
                continue;
            }

            Vector2 offset = touch.position - center;
            joystickDirection = Vector2.ClampMagnitude(offset, JoystickRadius) / JoystickRadius;
        }
    }

    private void OnGUI()
    {
        if (!Input.touchSupported)
        {
            return;
        }

        Rect safeArea = Screen.safeArea;
        Vector2 center = new Vector2(safeArea.xMin + 105f, safeArea.yMin + 105f);
        float guiCenterY = Screen.height - center.y;
        Rect baseRect = new Rect(center.x - 86f, guiCenterY - 86f, 172f, 172f);
        Vector2 knobCenter = center + joystickDirection * JoystickRadius;
        Rect knobRect = new Rect(knobCenter.x - 28f, Screen.height - knobCenter.y - 28f, 56f, 56f);

        Color oldColor = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.28f);
        GUI.Box(baseRect, "");
        GUI.color = new Color(1f, 1f, 1f, 0.8f);
        GUI.Box(knobRect, "Move");
        GUI.color = oldColor;

        if (!string.IsNullOrEmpty(NearbyAnimalHint) &&
            NearbyAnimalHint.StartsWith("Press E to meet ", System.StringComparison.Ordinal))
        {
            float buttonWidth = Mathf.Min(180f, safeArea.width * 0.32f);
            Rect interactRect = new Rect(
                safeArea.xMax - buttonWidth - 24f,
                Screen.height - safeArea.yMin - 106f,
                buttonWidth,
                82f);
            if (GUI.Button(interactRect, "Meet animal"))
            {
                interactButtonPressed = true;
            }
        }
    }

    public void SaveProgress(List<string> collection, int currentLevel)
    {
        if (multiplayer != null)
        {
            multiplayer.SaveProgress(currentLevel, collection);
        }
    }

    public void MergeCloudProgress(int currentLevel, string[] savedCollection)
    {
        game.MergeCloudProgress(currentLevel, savedCollection);
    }

}
