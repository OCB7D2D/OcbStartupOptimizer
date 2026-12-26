using System;
using System.Collections.Generic;
using System.IO;

public class StartupOptimizerCMD : ConsoleCmdAbstract
{

    public override string[] getCommands()
    {
        return new string[] { "StartupOptimizer", "optimizer" };
    }

    public override string getDescription() =>
        "Cleanup after OCB Startup Optimizer has ran";

    public override string getHelp() =>
        "optimizer cleanup: remove the `.org` backups once optimization was successful\n";

    public override bool IsExecuteOnClient => false;
    public override bool AllowedInMainMenu => true;

    public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
    {

        if (_params.Count == 1 && _params[0] == "cleanup")
        {

            var bundles = StartupOptimizer.GetAllAssetBundles();
            long size_before = 0; long size_after = 0;
            var removed = 0; var failed = 0;

            foreach (var bundle in bundles)
            {
                try
                {
                    if (!File.Exists(bundle + ".org")) continue;
                    long before = new FileInfo(bundle + ".org").Length;
                    long after = new FileInfo(bundle).Length;
                    Output("Deleting {0}", bundle + ".org");
                    File.Delete(bundle + ".org");
                    size_before += before;
                    size_after += after;
                    removed += 1;
                }
                catch (Exception ex)
                {
                    Output("Failed to delete {0}", bundle + ".org");
                    Output("Error given: {0}", ex.Message);
                    failed += 1;
                }
            }

            if (removed > 0)
            {
                Output("Removed {0} asset bundle backups", removed);
                Output("Asset Bundle sizes before optimizer: {0}", FormatSize(size_before));
                Output("Asset Bundle sizes after optimizer: {0}", FormatSize(size_after));
            }

            if (failed > 0)
            {
                Output("Failed to remove {0} asset bundle backups", failed);
            }
            else if (removed == 0)
            {
                Output("Nothing to clean up, all good!");
            }

        }
        else
        {
            Output("Only `cleanup` command is available");
        }

    }

    private static void Output(string format, params object[] args)
    {
        SingletonMonoBehaviour<SdtdConsole>.Instance.Output(format, args);
    }

    // Load all suffixes in an array
    static readonly string[] suffixes =
        { "Bytes", "KB", "MB", "GB", "TB", "PB" };
    public static string FormatSize(Int64 bytes)
    {
        int counter = 0;
        decimal number = (decimal)bytes;
        while (Math.Round(number / 1024) >= 1)
        {
            number = number / 1024;
            counter++;
        }
        return string.Format("{0:n1}{1}", number, suffixes[counter]);
    }

}
