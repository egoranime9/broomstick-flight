using UnityEngine;

/// <summary>
/// Развевающийся флаг: волна бежит по ткани от места крепления к свободному краю.
/// Pennant — вымпел на флагштоке (крепится к древку, вертикальной оси через начало координат).
/// Banner — знамя, висящее с перекладины (крепится верхним краем).
/// Меш копируется, так что каждый флаг колышется сам по себе. Работает, только пока флаг виден.
/// </summary>
[RequireComponent(typeof(MeshFilter))]
public class FlagWave : MonoBehaviour
{
    public enum Mode { Pennant, Banner }

    [SerializeField] private Mode mode = Mode.Pennant;
    [Tooltip("Размах колыхания на свободном краю, м")]
    [SerializeField] private float amplitude = 0.12f;
    [Tooltip("Скорость волны")]
    [SerializeField] private float speed = 3f;
    [Tooltip("Длина волны вдоль флага, м")]
    [SerializeField] private float waveLength = 1.1f;

    public void Configure(Mode newMode, float newAmplitude, float newSpeed, float newWaveLength)
    {
        mode = newMode;
        amplitude = newAmplitude;
        speed = newSpeed;
        waveLength = newWaveLength;
    }

    Mesh _mesh;
    Renderer _renderer;
    Vector3[] _base;
    Vector3[] _work;
    float[] _along;
    float[] _weight;
    int _swayAxis;
    float _phase;

    void Start()
    {
        var filter = GetComponent<MeshFilter>();
        if (filter.sharedMesh == null) { enabled = false; return; }
        _renderer = GetComponent<Renderer>();
        _mesh = Instantiate(filter.sharedMesh);
        _mesh.name = filter.sharedMesh.name + " (wave)";
        _mesh.MarkDynamic();
        filter.sharedMesh = _mesh;

        _base = _mesh.vertices;
        _work = new Vector3[_base.Length];
        _along = new float[_base.Length];
        _weight = new float[_base.Length];

        // Ткань тонкая: ось с наименьшим размером — та, вдоль которой она колышется
        Vector3 size = _mesh.bounds.size;
        _swayAxis = size.x < size.y ? (size.x < size.z ? 0 : 2) : (size.y < size.z ? 1 : 2);

        float maxAlong = 0.001f;
        float top = _mesh.bounds.max.y;
        for (int i = 0; i < _base.Length; i++)
        {
            Vector3 v = _base[i];
            float along = mode == Mode.Banner
                ? top - v.y
                : (_swayAxis == 2 ? Mathf.Abs(v.x) : Mathf.Abs(v.z));     // расстояние от древка
            _along[i] = along;
            maxAlong = Mathf.Max(maxAlong, along);
        }
        for (int i = 0; i < _base.Length; i++)
            _weight[i] = Mathf.Clamp01(_along[i] / maxAlong);

        var bounds = _mesh.bounds;
        bounds.Expand(amplitude * 3f);
        _mesh.bounds = bounds;
        _phase = Random.value * 10f;
    }

    void Update()
    {
        if (_mesh == null || (_renderer != null && !_renderer.isVisible)) return;

        float t = Time.time * speed + _phase;
        float k = Mathf.PI * 2f / Mathf.Max(0.05f, waveLength);
        for (int i = 0; i < _base.Length; i++)
        {
            Vector3 v = _base[i];
            float w = _weight[i];
            float wave = Mathf.Sin(t - _along[i] * k) + 0.35f * Mathf.Sin(t * 1.7f - _along[i] * k * 2.3f);
            v[_swayAxis] += wave * amplitude * w * (0.5f + 0.5f * w);
            if (mode == Mode.Pennant)
                v.y += Mathf.Sin(t * 0.8f + _along[i] * 2f) * amplitude * 0.2f * w;
            _work[i] = v;
        }
        _mesh.vertices = _work;
        _mesh.RecalculateNormals();
    }
}
