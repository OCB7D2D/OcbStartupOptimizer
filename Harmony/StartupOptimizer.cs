using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Extra.Decompressors.LZ4;
using SevenZip.Compression.LZMA;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityEngine;

public class StartupOptimizer : IModApi
{

    public static bool FileIsAssetBundle(string path)
    {
        try
        {
            if (Path.GetExtension(path) == ".unity3d")
                return true;

            byte[] buffer = new byte[7];
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                fs.Read(buffer, 0, buffer.Length);
                fs.Close();
            }
            return System.Text.Encoding.UTF8.GetString(buffer, 0, buffer.Length) == "UnityFS";
        }
        catch { return false; }
    }

    public static bool ContainsLZMA(AssetBundleFile bundle)
    {
        AssetsFileReader reader = bundle.reader;
        reader.Position = 0L;
        if (bundle.Read(reader, allowCompressed: true))
        {
            reader.Position = bundle.bundleHeader6.GetBundleInfoOffset();
            int compressedSize = (int)bundle.bundleHeader6.compressedSize;
            int decompressedSize = (int)bundle.bundleHeader6.decompressedSize;

            MemoryStream memoryStream;
            switch (bundle.bundleHeader6.GetCompressionType())
            {
                case 1:
                    using (MemoryStream compressedStream = new MemoryStream(reader.ReadBytes(compressedSize)))
                    {
                        memoryStream = new MemoryStream();
                        SevenZipHelper.StreamDecompress(compressedStream,
                            memoryStream, compressedSize, decompressedSize);
                    }
                    break;
                case 2:
                case 3:
                    byte[] buffer = new byte[bundle.bundleHeader6.decompressedSize];
                    using (MemoryStream input = new MemoryStream(reader.ReadBytes(compressedSize)))
                    {
                        Lz4DecoderStream lz4DecoderStream = new Lz4DecoderStream(input);
                        lz4DecoderStream.Read(buffer, 0, (int)bundle.bundleHeader6.decompressedSize);
                        lz4DecoderStream.Dispose();
                    }
                    memoryStream = new MemoryStream(buffer);
                    break;
                default:
                    memoryStream = null;
                    break;
            }

            if (bundle.bundleHeader6.GetCompressionType() != 0)
            {
                AssetsFileReader assetsFileReader;
                using (assetsFileReader = new AssetsFileReader(memoryStream))
                {
                    assetsFileReader.Position = 0L;
                    bundle.bundleInf6.Read(0L, assetsFileReader);
                }
            }

            reader.Position = bundle.bundleHeader6.GetFileDataOffset();
            for (int l = 0; l < bundle.bundleInf6.blockCount; l++)
            {
                if (bundle.bundleInf6.blockInf[l].GetCompressionType() == 1) return true;
            }

            return false;
        }

        return false;
    }

    public void InitMod(Mod mod)
    {
        Log.Out("[OcbStartupOptimizer] Loading");

        List<Tuple<AssetBundleRecompressOperation, long>> tasks =
            new List<Tuple<AssetBundleRecompressOperation, long>>();

        List<string> bundles = GetAllAssetBundles();

        if (bundles.Count == 0)
        {
            Log.Out("[OcbStartupOptimizer] No asset bundles found, skip optimizer!");
            return;
        }

        CreateOptimizationTasks(bundles, tasks);

        if (tasks.Count == 0)
        {
            Log.Out("[OcbStartupOptimizer] Found {0} optimized asset bundle(s), all good!",
                bundles.Count);
            return;
        }

        Log.Out("[OcbStartupOptimizer] Start optimization of {0} asset bundle(s)",
            tasks.Count);

        Stopwatch stopWatch = new Stopwatch();
        stopWatch.Start();

        while (true)
        {
            long sizes = 0;
            float progress = 0;
            var waiting = tasks.Count;
            foreach (var op in tasks)
            {
                sizes += op.Item2;
                progress += op.Item2 * op.Item1.progress;
                if (op.Item1.isDone) waiting -= 1;
            }
            if (waiting == 0) break;
            Log.Out("[OcbStartupOptimizer] optimization pending {1}/{2} ({0:0.00}%)",
                100 * progress / sizes, waiting, tasks.Count);
            Thread.Sleep(400);
        }

        stopWatch.Stop();

        // Swap files here rather than in the `completed` callbacks, as
        // those only run after `InitMod` has returned the main thread
        int optimized = 0;
        foreach (var op in tasks)
        {
            if (ReplaceWithOptimized(op.Item1)) optimized += 1;
        }

        Log.Out("[OcbStartupOptimizer] Optimized {0}/{1} asset bundle(s) in {2}s",
            optimized, tasks.Count, stopWatch.Elapsed.TotalSeconds);

        if (optimized == 0) return;

        Log.Warning("[OcbStartupOptimizer] Original asset bundles are still there, just in case!");
        Log.Warning("[OcbStartupOptimizer] Once you verified everything is working, you may");
        Log.Warning("[OcbStartupOptimizer]  execute `optimizer cleanup` in the console");

    }

    // Move the recompressed bundle in place and keep the original as `.org`
    private static bool ReplaceWithOptimized(AssetBundleRecompressOperation op)
    {
        string path = op.inputPath;
        string backup = path + ".org";
        try
        {
            if (op.result != AssetBundleLoadResult.Success)
            {
                Log.Error("[OcbStartupOptimizer] Error optimizing {0}: {1}",
                    path, op.humanReadableResult);
                return false;
            }
            // Swaps in one step and overwrites any outdated backup
            // (e.g. left over from before the mod has been updated)
            File.Replace(op.outputPath, path, backup);
            Log.Out("[OcbStartupOptimizer] Optimized {0}", path);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("[OcbStartupOptimizer] Error replacing {0}: {1}", path, ex.Message);
            try
            {
                // Never leave a mod without its asset bundle
                if (!File.Exists(path) && File.Exists(backup)) File.Move(backup, path);
                if (File.Exists(path) && File.Exists(op.outputPath)) File.Delete(op.outputPath);
            }
            catch (Exception restore)
            {
                Log.Error("[OcbStartupOptimizer] Error restoring {0}: {1}", path, restore.Message);
            }
            return false;
        }
    }

    public static List<string> GetAllAssetBundles()
    {
        List<string> bundles = new List<string>();
        foreach (Mod other in ModManager.loadedMods.list)
        {
            CollectAssetBundles(Path.Combine(
                other.Path, "Resources"),
                bundles);
            CollectAssetBundles(Path.Combine(
                other.Path, "Assets"),
                bundles);
        }

        return bundles;
    }

    public static void CollectAssetBundles(string path, List<string> bundles)
    {
        if (Directory.Exists(path) == false) return;
        foreach (var file in Directory.GetFiles(path))
        {
            try
            {
                if (file.EndsWith(".tmp")) continue;
                if (file.EndsWith(".org")) continue;
                if (file.EndsWith(".bac")) continue;
                if (file.EndsWith(".fast")) continue;
                if (!FileIsAssetBundle(file)) continue;
                bundles.Add(file);
            }
            catch { }
        }
    }

    private static void CreateOptimizationTasks( List<string> bundles,
        List<Tuple<AssetBundleRecompressOperation, long>> ops)
    {
        foreach (var file in bundles)
        {
            try
            {
                long size;
                AssetsManager assetsManager = new AssetsManager();
                BundleFileInstance bundle = assetsManager.LoadBundleFile(file, false);
                try
                {
                    if (!ContainsLZMA(bundle.file)) continue;
                    size = bundle.file.bundleHeader6.totalFileSize;
                }
                // Release the file handle for every inspected bundle
                finally { bundle.file.Close(); }
                // Log.Out("Collected {0}", file);
                if (File.Exists(file + ".fast"))
                {
                    // Log.Out("Remove old {0}.fast", file);
                    File.Delete(file + ".fast");
                }
                if (File.Exists(file + ".fast.tmp"))
                {
                    // Log.Out("Remove old {0}.fast.tmp", file);
                    File.Delete(file + ".fast.tmp");
                }
                // Log.Out("Starting async bundle recompression");
                ops.Add(new Tuple<AssetBundleRecompressOperation, long>(
                    AssetBundle.RecompressAssetBundleAsync(file,
                        file + ".fast", BuildCompression.LZ4Runtime),
                    size));
            }
            catch (Exception ex)
            {
                Log.Error("[OcbStartupOptimizer] Error optimizing {0}: {1}", file, ex.Message);
            }
        }
    }

}
