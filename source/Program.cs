// Youtubers Life bug fixes, applied to YoutubersLife_Data/Managed/Assembly-CSharp.dll.
//
//   1. Concert venues 2/3 never unlock      -> also unlock at 100k / 1M subscribers
//   2. Opening-act gigs never use venue 3   -> top-10 organizers book venue 3
//   3. Fashion "total color look" check     -> compare the outfit's two colors
//   4. Notification wait time never saved   -> save data.waitTime
//   5. Can't select Station 1 when recording -> keep the station dropdown's value in sync
//
// Usage: Patcher <input dll> <output dll>
// Each fix checks whether it is already applied, so running this twice is safe.
// Exit codes: 0 = output written, 2 = nothing to do (all fixes present), 1 = error.

using System;
using System.Collections.Generic;
using System.IO;
using Mono.Cecil;
using YoutubersLifeFixes.Fixes;

namespace YoutubersLifeFixes
{
    public class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length != 2)
            {
                Console.WriteLine("Usage: Patcher <input Assembly-CSharp.dll> <output dll>");
                return 1;
            }

            string inputPath = args[0];
            string outputPath = args[1];

            DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(inputPath)));

            ReaderParameters readerParameters = new ReaderParameters();
            readerParameters.AssemblyResolver = resolver;
            readerParameters.ReadingMode = ReadingMode.Immediate;

            // Load the DLL into memory, so the input file isn't kept open.
            // This allows patching in place (input and output being the same file).
            AssemblyDefinition assembly;
            try
            {
                MemoryStream inputStream = new MemoryStream(File.ReadAllBytes(inputPath));
                assembly = AssemblyDefinition.ReadAssembly(inputStream, readerParameters);
            }
            catch (Exception e)
            {
                Console.WriteLine("[failed]  Could not read " + inputPath + ": " + e.Message);
                Console.WriteLine("Run this on the DLL inside YoutubersLife_Data/Managed, so the Unity DLLs next to it can be found.");
                return 1;
            }
            ModuleDefinition module = assembly.MainModule;

            List<IFix> fixes = new List<IFix>();
            fixes.Add(new VenueUnlockFix());
            fixes.Add(new OpeningActVenueFix());
            fixes.Add(new TotalColorLookFix());
            fixes.Add(new NotificationWaitTimeFix());
            fixes.Add(new StationSelectFix());

            int appliedCount = 0;
            try
            {
                foreach (IFix fix in fixes)
                {
                    bool changed = fix.Apply(module);
                    string status = changed ? "[applied]" : "[already]";
                    Console.WriteLine(status + " " + fix.Name);
                    if (changed)
                    {
                        appliedCount++;
                    }
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("[failed]  " + e.Message);
                Console.WriteLine("Nothing was written. The game version may differ from the one these fixes were made for.");
                return 1;
            }

            if (appliedCount == 0)
            {
                Console.WriteLine("All fixes are already present. Nothing written.");
                return 2;
            }

            // Build the patched DLL in memory first, so a failed write can't leave a half-written file.
            MemoryStream outputStream = new MemoryStream();
            assembly.Write(outputStream);

            try
            {
                bool patchingInPlace = string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase);
                string backupPath = inputPath + ".bak";
                if (patchingInPlace && !File.Exists(backupPath))
                {
                    File.Copy(inputPath, backupPath);
                    Console.WriteLine("Backed up the original to " + backupPath);
                }

                File.WriteAllBytes(outputPath, outputStream.ToArray());
            }
            catch (IOException e)
            {
                Console.WriteLine("[failed]  Could not write " + outputPath + ": " + e.Message);
                Console.WriteLine("Close Youtubers Life first - the game locks this file while it's running. Nothing was changed.");
                return 1;
            }
            catch (UnauthorizedAccessException e)
            {
                Console.WriteLine("[failed]  Could not write " + outputPath + ": " + e.Message);
                Console.WriteLine("Nothing was changed.");
                return 1;
            }

            Console.WriteLine("Wrote " + outputPath);
            return 0;
        }
    }
}
