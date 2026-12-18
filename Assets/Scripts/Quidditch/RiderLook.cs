using UnityEngine;

/// <summary>
/// Внешность игрока на метле: строка палитры (команда, цвет кожи, волосы) и номер на плаще.
/// Цвета берутся сдвигом палитры-текстуры через MaterialPropertyBlock — материал один на всех игроков.
/// Хранит ссылки на руки, плащ и биту — их будет двигать процедурная анимация (этап 9).
/// </summary>
public class RiderLook : MonoBehaviour
{
    const int PaletteRows = 16;

    [Tooltip("Строка палитры: 0–7 красные, 8–14 зелёные, 15 — судья")]
    [SerializeField] private int paletteRow;
    [Tooltip("Номер на плаще: 1–7, 8 — буква R (судья)")]
    [SerializeField] private int number = 1;

    [Header("Части (заполняются при сборке)")]
    public Transform armLeft;
    public Transform armRight;
    public Transform cape;
    public Transform bat;
    public Transform body;

    static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");

    public void Configure(int row, int shirtNumber)
    {
        paletteRow = row;
        number = shirtNumber;
        Apply();
    }

    void Awake() => Apply();

    void Apply()
    {
        var block = new MaterialPropertyBlock();
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (r is TrailRenderer) continue;
            r.GetPropertyBlock(block);
            if (r.name.StartsWith("Rider_Number"))
            {
                int k = Mathf.Clamp(number, 1, 8) - 1;
                block.SetVector(BaseMapSt, new Vector4(1f, 1f, (k % 4) * 0.25f, -(k / 4) * 0.5f));
            }
            else if (r.name.StartsWith("Rider_"))
            {
                block.SetVector(BaseMapSt, new Vector4(1f, 1f, 0f, -Mathf.Clamp(paletteRow, 0, PaletteRows - 1) / (float)PaletteRows));
            }
            else continue;
            r.SetPropertyBlock(block);
        }
    }

    void OnValidate()
    {
        if (isActiveAndEnabled) Apply();
    }
}
