using Battle.DiceAttackEffect;
using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TESTMod;

public static class ModResources
{
    public static readonly Dictionary<string, Sprite> ArtWorks = new Dictionary<string, Sprite>();
    public static void InitializeArtWorks(DirectoryInfo dir)
    {
        if (dir == null || !dir.Exists) return;
        foreach (var sub in dir.GetDirectories()) InitializeArtWorks(sub);
        foreach (var fileInfo in dir.GetFiles())
        {
            if (fileInfo.Name == ".gitkeep") continue;
            Texture2D texture2D = new Texture2D(2, 2);
            texture2D.LoadImage(File.ReadAllBytes(fileInfo.FullName));
            Sprite value = Sprite.Create(texture2D, new Rect(0f, 0f, texture2D.width, texture2D.height), new Vector2(0f, 0f));
            string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileInfo.FullName);
            ArtWorks[fileNameWithoutExtension] = value;
        }
    }

    public static readonly Dictionary<string, AssetBundle> assetBundles = new Dictionary<string, AssetBundle>();
    public static void AddAssets(DirectoryInfo dir)
    {
        if (dir == null || !dir.Exists) return;
        foreach (var sub in dir.GetDirectories()) AddAssets(sub);
        foreach (var fileInfo in dir.GetFiles())
        {
            if (fileInfo.Name == ".gitkeep") continue;
            var ext = fileInfo.Extension.ToLowerInvariant();
            if (ext == ".manifest" || ext == ".meta") continue;
            var ab = AssetBundle.LoadFromFile(fileInfo.FullName);
            if (ab == null) continue;
            string key = Path.GetFileNameWithoutExtension(fileInfo.Name);
            assetBundles[key] = ab;
        }
    }

    public static readonly Dictionary<string, AudioClip> audioClips = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);

    public static void AddAudioClips(DirectoryInfo dir)
    {
        if (dir == null || !dir.Exists) return;
        foreach (var sub in dir.GetDirectories()) AddAudioClips(sub);
        foreach (var f in dir.GetFiles())
        {
            string ext = f.Extension.ToLowerInvariant();
            if (ext != ".wav" && ext != ".mp3") continue;

            try
            {
                string key = Path.GetFileNameWithoutExtension(f.Name);
                AudioClip clip = LoadAudioClip(f.FullName, ext == ".mp3");
                if (clip != null) audioClips[key] = clip;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Audio] Load failed: {f.FullName}\n{e}");
            }
        }
    }

    private static AudioClip LoadAudioClip(string path, bool mp3)
    {
        using WaveStream reader = mp3 ? new Mp3FileReader(path) : new WaveFileReader(path);
        var provider = reader.ToSampleProvider();
        int channels = provider.WaveFormat.Channels;
        int sampleCount = checked((int)(reader.Length / reader.WaveFormat.BlockAlign * channels));
        var samples = new float[sampleCount];
        int read = 0;
        while (read < samples.Length)
        {
            int count = provider.Read(samples, read, samples.Length - read);
            if (count == 0) break;
            read += count;
        }

        int frames = read / channels;
        if (frames == 0) return null;

        Array.Resize(ref samples, frames * channels);
        var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(path), frames, channels, provider.WaveFormat.SampleRate, stream: false);
        clip.SetData(samples, 0);
        return clip;
    }

    internal static readonly Dictionary<string, Type> DiceEffects = new();

    internal static void AddDiceEffect()
    {
        const string prefix = "DiceAttackEffect_";
        foreach (Type type in ModInitializer.Assembly.GetTypes())
        {
            if (type.IsAbstract || type.ContainsGenericParameters || !type.IsSubclassOf(typeof(DiceAttackEffect))) continue;
            if (!type.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;

            DiceEffects.Add(type.Name.Substring(prefix.Length), type);
        }
    }
}
