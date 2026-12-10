using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

/// <summary>本机跨工程角色声库。保留音频参考，使更换声纹模型后仍可重新提取特征。</summary>
public sealed class SpeakerVoiceLibrary(string directory)
{
    private readonly string root = Path.GetFullPath(directory);

    /// <summary>枚举已完成登记的角色。</summary>
    public IReadOnlyList<ProjectSpeaker> ReadProfiles()
    {
        if (!Directory.Exists(root))
        {
            return [];
        }
        var profiles = new List<ProjectSpeaker>();
        foreach (var path in Directory.EnumerateDirectories(root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(path), "N", out var id))
            {
                continue;
            }
            try
            {
                profiles.Add(ReadProfile(path, id));
            }
            catch (IOException) when (!Directory.Exists(path))
            {
                // A concurrent removal moved this entry out of the visible library.
            }
        }
        return profiles.OrderBy(profile => profile.Name, StringComparer.Ordinal).ThenBy(profile => profile.Id).ToArray();
    }

    /// <summary>提交已规范化的独讲话样，同一角色相同的录音只保存一份。</summary>
    public async Task<ProjectSpeaker> RegisterAsync(ProjectSpeaker profile, string wavPath, CancellationToken token = default)
    {
        profile.Validate();
        await using var registration = await LockAsync(token).ConfigureAwait(false);
        var destination = Path.Combine(root, profile.Id.ToString("N"));
        var exists = Directory.Exists(destination);
        if (exists)
        {
            profile = ReadProfile(destination, profile.Id);
        }
        var staging = Path.Combine(root, ".add-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var pending = Path.Combine(staging, "pending.wav");
            await CopyAsync(wavPath, pending, token).ConfigureAwait(false);
            string hash;
            await using (var input = File.OpenRead(pending))
            {
                hash = Convert.ToHexString(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
            }
            token.ThrowIfCancellationRequested();
            if (exists)
            {
                var sample = Path.Combine(destination, hash + ".wav");
                if (!File.Exists(sample))
                {
                    File.Move(pending, sample);
                }
            }
            else
            {
                File.Move(pending, Path.Combine(staging, hash + ".wav"));
                var metadata = JsonSerializer.SerializeToUtf8Bytes(profile, AegiNextPersistenceContext.Default.ProjectSpeaker);
                await File.WriteAllBytesAsync(Path.Combine(staging, "profile.json"), metadata, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                Directory.Move(staging, destination);
            }
            return profile;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, true);
            }
        }
    }

    /// <summary>复制本次分析所需的参考录音，任务不受后续声库编辑影响。</summary>
    public async Task<IReadOnlyList<SpeakerVoiceSample>> CaptureAsync(string destination, CancellationToken token = default)
    {
        if (!Directory.Exists(root))
        {
            return [];
        }
        await using var registration = await LockAsync(token).ConfigureAwait(false);
        Directory.CreateDirectory(destination);
        var samples = new List<SpeakerVoiceSample>();
        foreach (var profile in ReadProfiles())
        {
            foreach (var sample in Directory.EnumerateFiles(Path.Combine(root, profile.Id.ToString("N")), "*.wav").Order(StringComparer.Ordinal))
            {
                var target = Path.Combine(destination, $"{profile.Id:N}-{Path.GetFileName(sample)}");
                await CopyAsync(sample, target, token).ConfigureAwait(false);
                samples.Add(new(profile, target));
            }
        }
        return samples;
    }

    /// <summary>移除个人声库中的角色及参考录音。</summary>
    public async Task RemoveAsync(Guid id, CancellationToken token = default)
    {
        await using var registration = await LockAsync(token).ConfigureAwait(false);
        var path = Path.Combine(root, id.ToString("N"));
        if (Directory.Exists(path))
        {
            var removed = Path.Combine(root, ".removed-" + Guid.NewGuid().ToString("N"));
            Directory.Move(path, removed);
            Directory.Delete(removed, true);
        }
    }

    private static ProjectSpeaker ReadProfile(string path, Guid id)
    {
        using var stream = new FileStream(Path.Combine(path, "profile.json"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var profile = JsonSerializer.Deserialize(stream, AegiNextPersistenceContext.Default.ProjectSpeaker);
        if (profile is null || profile.Id != id)
        {
            throw new InvalidDataException("Invalid speaker library identity.");
        }
        profile.Validate();
        return profile;
    }

    private async Task<FileStream> LockAsync(CancellationToken token)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "library.lock");
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error) when ((error.HResult & 0xffff) is 11 or 32 or 33 or 35)
            {
                await Task.Delay(50, token).ConfigureAwait(false);
            }
        }
    }

    private static async Task CopyAsync(string from, string to, CancellationToken token)
    {
        await using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        await using var target = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        await source.CopyToAsync(target, token).ConfigureAwait(false);
    }
}
