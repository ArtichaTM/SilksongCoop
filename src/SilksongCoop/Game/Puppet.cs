using System.Collections.Generic;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// The partner's Hornet (D23, D36): plain tk2d sprites that copy the partner's body, attached effects and
/// thrown tools frame by frame, with a name tag. Recolors the cloak via Hornet's <c>_HueShift</c> shader
/// derived from the configured tint so her mask and body keep their natural colours.
/// </summary>
internal sealed class Puppet
{
    private const float TagHeight = 2.4f;
    private const float GrayscaleSaturation = 0.05f;
    private const float MutedSaturation = 0.25f;
    private const float WhiteValue = 0.95f;
    private static readonly int HueProp = Shader.PropertyToID("_HueShift");
    private static readonly int DesatProp = Shader.PropertyToID("_Desaturation");
    private static readonly int BlackThreadProp = Shader.PropertyToID("_BlackThreadAmount");

    private readonly GameObject _root;
    private readonly tk2dSprite _body;
    private readonly MeshRenderer _bodyRenderer;
    private readonly Transform _tag;
    private readonly Dictionary<int, tk2dSprite> _effects = [];
    private readonly Dictionary<int, tk2dSprite> _tools = [];
    private readonly Dictionary<int, SpriteRenderer> _flatTools = [];
    private readonly Dictionary<Material, Material> _cloakMaterials = [];
    private readonly HashSet<int> _seen = [];
    private Color _tint;
    private Color _cloakTint;
    private Material? _cloakSource;
    private Material? _cloakApplied;
    private Shader? _dyeShader;
    private bool _effectsShown;
    private float _z;
    private int _sortingLayer;
    private int _sortingOrder;

    public Puppet(string name, Color tint)
    {
        _tint = tint;
        _root = new GameObject("SilksongCoop Partner");
        Object.DontDestroyOnLoad(_root);
        _body = NewSprite("Body", _root.transform);
        _bodyRenderer = _body.GetComponent<MeshRenderer>();
        _tag = NewTag(name);
        _root.SetActive(false);
    }

    public Transform Root => _root.transform;

    public bool Visible => _root.activeSelf;

    public void SetTint(Color tint)
    {
        _tint = tint;
        foreach (tk2dSprite sprite in _effects.Values)
        {
            sprite.color = tint;
        }
    }

    public void Hide() => _root.SetActive(false);

    /// <summary>Draws the body of one received frame; it stays hidden while the partner's is.</summary>
    public void ShowBody(bool bodyShown, bool effectsShown, SpriteFrame body)
    {
        _root.SetActive(true);
        CopySorting();
        _effectsShown = effectsShown;
        _z = GameRefs.Hero is { } hero ? hero.transform.position.z + 0.001f : 0f;
        _root.transform.position = new Vector3(body.Position.x, body.Position.y, _z);
        // A pose from a collection not loaded here keeps the last known pose rather than vanishing.
        bool drawn = body.ApplyTo(_body, _z, Color.white) || _body.Collection;
        if (!PaintCloak(_bodyRenderer))
        {
            _body.color = (Color)body.Color * _tint;
        }
        _body.gameObject.SetActive(bodyShown && drawn);
        _tag.position = new Vector3(body.Position.x, body.Position.y + TagHeight, _z);
    }

    /// <summary>The effects and tools of the frame whose body was drawn last.</summary>
    public void ShowExtras(List<SpriteFrame> effects, List<SpriteFrame> tools)
    {
        // The tint marks tk2d attacks; plain sprites (glows, lights, tools) keep their colours.
        int order = _sortingOrder + 1;
        Sync(_effects, effects.FindAll(frame => !frame.IsFlat), _effectsShown, _tint, order);
        Sync(_tools, tools.FindAll(frame => !frame.IsFlat), true, Color.white, order, report: true);
        List<SpriteFrame> flat = tools.FindAll(frame => frame.IsFlat);
        if (_effectsShown)
        {
            flat.AddRange(effects.FindAll(frame => frame.IsFlat));
        }
        SyncFlat(flat);
    }

    public void Destroy()
    {
        ClearCloakMaterials();
        Object.Destroy(_root);
    }

    /// <summary>Applies Hornet's cloak-only hue/desaturation shader from <see cref="_tint"/>.</summary>
    private bool PaintCloak(MeshRenderer renderer)
    {
        Material? current = renderer.sharedMaterial;
        if (!current)
        {
            return false;
        }
        if (current == _cloakApplied)
        {
            if (_cloakTint == _tint)
            {
                return true;
            }
            if (_cloakSource)
            {
                current = _cloakSource;
            }
        }
        Shader? dye = DyeShader();
        if (!current!.HasProperty(HueProp) && !dye)
        {
            return false;
        }
        Color.RGBToHSV(_tint, out float hue, out float sat, out float val);
        if (sat < GrayscaleSaturation && val >= WhiteValue)
        {
            _cloakSource = current;
            _cloakApplied = current;
            _cloakTint = _tint;
            renderer.sharedMaterial = current;
            return true;
        }
        if (!_cloakMaterials.TryGetValue(current, out Material? own) || !own)
        {
            own = new Material(current);
            _cloakMaterials[current] = own;
        }
        else
        {
            own.shader = current.shader;
            own.CopyPropertiesFromMaterial(current);
        }
        if (!own.HasProperty(HueProp) && dye)
        {
            own.shader = dye;
        }
        if (sat < GrayscaleSaturation)
        {
            own.DisableKeyword("CAN_HUESHIFT");
            own.EnableKeyword("CAN_DESATURATE");
            own.SetFloat(DesatProp, 1f);
        }
        else
        {
            own.EnableKeyword("CAN_HUESHIFT");
            own.SetFloat(HueProp, hue);
            if (sat < MutedSaturation)
            {
                own.EnableKeyword("CAN_DESATURATE");
                own.SetFloat(DesatProp, 1f - (sat / MutedSaturation));
            }
            else
            {
                own.DisableKeyword("CAN_DESATURATE");
            }
        }
        if (own.IsKeywordEnabled("BLACKTHREAD")
            && own.HasProperty(BlackThreadProp)
            && own.GetFloat(BlackThreadProp) < 0.8f)
        {
            own.DisableKeyword("BLACKTHREAD");
        }
        _cloakSource = current;
        _cloakApplied = own;
        _cloakTint = _tint;
        renderer.sharedMaterial = own;
        return true;
    }

    private Shader? DyeShader()
    {
        if (!_dyeShader && GameRefs.Hero is { } hero && hero.TryGetComponent(out MeshRenderer renderer))
        {
            Material? material = renderer.sharedMaterial;
            if (material && material.HasProperty(HueProp))
            {
                _dyeShader = material.shader;
            }
        }
        return _dyeShader;
    }

    private void ClearCloakMaterials()
    {
        foreach (Material material in _cloakMaterials.Values)
        {
            if (material)
            {
                Object.Destroy(material);
            }
        }
        _cloakMaterials.Clear();
        _cloakSource = null;
        _cloakApplied = null;
    }

    private void Sync(
        Dictionary<int, tk2dSprite> shown,
        List<SpriteFrame> frames,
        bool enabled,
        Color tint,
        int order,
        bool report = false
    )
    {
        _seen.Clear();
        foreach (SpriteFrame frame in frames)
        {
            _seen.Add(frame.Key);
            if (!shown.TryGetValue(frame.Key, out tk2dSprite? sprite) || !sprite)
            {
                sprite = NewSprite("Effect", _root.transform);
                shown[frame.Key] = sprite;
            }
            sprite.GetComponent<MeshRenderer>().sortingOrder = order;
            sprite.gameObject.SetActive(enabled && frame.ApplyTo(sprite, _z, tint));
            if (report && sprite.gameObject.activeSelf)
            {
                SpriteCollections.ReportDrawn(frame, sprite);
            }
        }
        foreach (KeyValuePair<int, tk2dSprite> entry in shown)
        {
            if (!_seen.Contains(entry.Key) && entry.Value)
            {
                entry.Value.gameObject.SetActive(false);
            }
        }
    }

    private void SyncFlat(List<SpriteFrame> frames)
    {
        _seen.Clear();
        foreach (SpriteFrame frame in frames)
        {
            _seen.Add(frame.Key);
            if (!_flatTools.TryGetValue(frame.Key, out SpriteRenderer? renderer) || !renderer)
            {
                renderer = new GameObject("Flat Tool").AddComponent<SpriteRenderer>();
                renderer.transform.SetParent(_root.transform, false);
                renderer.color = _tint;
                _flatTools[frame.Key] = renderer;
            }
            renderer.gameObject.SetActive(frame.ApplyTo(renderer, _z, Color.white));
        }
        foreach (KeyValuePair<int, SpriteRenderer> entry in _flatTools)
        {
            if (!_seen.Contains(entry.Key) && entry.Value)
            {
                entry.Value.gameObject.SetActive(false);
            }
        }
    }

    private void CopySorting()
    {
        if (GameRefs.Hero is not { } hero || !hero.TryGetComponent(out MeshRenderer renderer))
        {
            return;
        }
        if (renderer.sortingLayerID == _sortingLayer && renderer.sortingOrder == _sortingOrder)
        {
            return;
        }
        _sortingLayer = renderer.sortingLayerID;
        _sortingOrder = renderer.sortingOrder;
        foreach (MeshRenderer child in _root.GetComponentsInChildren<MeshRenderer>(true))
        {
            child.sortingLayerID = _sortingLayer;
        }
        _body.GetComponent<MeshRenderer>().sortingOrder = _sortingOrder;
        _tag.GetComponent<MeshRenderer>().sortingOrder = _sortingOrder + 10;
    }

    private tk2dSprite NewSprite(string name, Transform parent)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        tk2dSprite sprite = go.AddComponent<tk2dSprite>();
        sprite.color = _tint;
        go.GetComponent<MeshRenderer>().sortingLayerID = _sortingLayer;
        return sprite;
    }

    private Transform NewTag(string name)
    {
        GameObject go = new("Name");
        go.transform.SetParent(_root.transform, false);
        TextMesh text = go.AddComponent<TextMesh>();
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.font = font;
        text.text = name;
        text.fontSize = 48;
        text.characterSize = 0.05f;
        text.anchor = TextAnchor.LowerCenter;
        text.alignment = TextAlignment.Center;
        text.color = Color.white;
        go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        return go.transform;
    }
}
