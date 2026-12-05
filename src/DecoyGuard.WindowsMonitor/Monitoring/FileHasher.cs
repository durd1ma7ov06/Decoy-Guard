using System.Security.Cryptography;

namespace DecoyGuard.WindowsMonitor.Monitoring;

public static class FileHasher
{
    public const double EncryptionEntropyThreshold = 7.2;

    public static async Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken)
    {
        var (sha, _) = await ComputeSha256AndEntropyAsync(path, cancellationToken);
        return sha;
    }

    public static async Task<(string Sha256, double Entropy)> ComputeSha256AndEntropyAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 81920,
            useAsync: true);

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var byteCounts = new long[256];
        long totalBytes = 0;
        var buffer = new byte[81920];
        int bytesRead;

        while ((bytesRead = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            sha.AppendData(buffer, 0, bytesRead);
            totalBytes += bytesRead;
            for (int i = 0; i < bytesRead; i++)
            {
                byteCounts[buffer[i]]++;
            }
        }

        string hex = Convert.ToHexString(sha.GetHashAndReset());
        double entropy = CalculateShannonEntropy(byteCounts, totalBytes);
        return (hex, Math.Round(entropy, 3));
    }

    public static double CalculateShannonEntropy(long[] byteCounts, long totalBytes)
    {
        if (totalBytes <= 0)
        {
            return 0.0;
        }

        double entropy = 0.0;
        for (int i = 0; i < 256; i++)
        {
            if (byteCounts[i] <= 0)
            {
                continue;
            }

            double p = (double)byteCounts[i] / totalBytes;
            entropy -= p * Math.Log2(p);
        }

        return entropy;
    }

    public static async Task<(bool Success, string? Sha256, double? Entropy, string? ErrorMessage)> ComputeWithRetryAsync(
        string path,
        int maxAttempts = 4,
        int delayMs = 80,
        CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var (sha, entropy) = await ComputeSha256AndEntropyAsync(path, cancellationToken);
                return (true, sha, entropy, null);
            }
            catch (FileNotFoundException ex)
            {
                return (false, null, null, ex.Message);
            }
            catch (DirectoryNotFoundException ex)
            {
                return (false, null, null, ex.Message);
            }
            catch (IOException ex) when (attempt < maxAttempts)
            {
                await Task.Delay(delayMs * attempt, cancellationToken);
                if (attempt == maxAttempts)
                {
                    return (false, null, null, ex.Message);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (false, null, null, ex.Message);
            }
        }

        return (false, null, null, "Faylni o‘qib bo‘lmadi.");
    }
}
