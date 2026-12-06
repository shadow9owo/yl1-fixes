// Youtubers Life bug fixes, applied to YoutubersLife_Data/Managed/Assembly-CSharp.dll.
//
//   1. Concert venues 2/3 never unlock        -> also unlock at 100k / 1M subscribers
//   2. Opening-act gigs never use venue 3     -> top-10 organizers book venue 3
//   3. Fashion "total color look" check       -> compare the outfit's two colors
//   4. Notification wait time never saved     -> save data.waitTime
//   5. Can't select Station 1 when recording  -> keep the station dropdown's value in sync
//   6. Guest Star appearances can lose 10k subs -> never take subscribers away
//   7. Radiofy station buttons flash on hover  -> only hide them when the mouse really leaves the station
//   8. Collaborator stuck after you use their PC -> send them back to edit when the PC is free
//   9. Public concert job books a disco party  -> pick the concert venue when accepting
//  10. Play button award lost if you're away   -> only hand out milestones while you're home
//  11. Overdue events drag you there late      -> skip booked events that already ended while you were away
//  12. Mini-stories after school/exams/events never show (Dad's letters) -> raise them once you're home and free
//
// Usage:   Patcher <input dll> <output dll>
//          Input and output may be the same file; the original is then backed up to <dll>.bak.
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
        private const int ExitWritten = 0;
        private const int ExitError = 1;
        private const int ExitNothingToDo = 2;

        public static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("Usage: Patcher <input Assembly-CSharp.dll> <output dll>");
                return ExitError;
            }

            string inputPath = args[0];
            string outputPath;

            if (args.Length < 2)
            {
                outputPath = inputPath;
            }else
            {
                outputPath = args[1];   
            }

            AssemblyDefinition assembly = ReadAssembly(inputPath);
            if (assembly == null)
            {
                return ExitError;
            }

            int appliedCount = ApplyFixes(assembly.MainModule);
            if (appliedCount < 0)
            {
                return ExitError;
            }
            if (appliedCount == 0)
            {
                Console.WriteLine("All fixes are already present. Nothing written.");
                return ExitNothingToDo;
            }

            return WriteAssembly(assembly, inputPath, outputPath) ? ExitWritten : ExitError;
        }

        private static List<IFix> AllFixes()
        {
            List<IFix> fixes = new List<IFix>();
            fixes.Add(new VenueUnlockFix());
            fixes.Add(new OpeningActVenueFix());
            fixes.Add(new TotalColorLookFix());
            fixes.Add(new NotificationWaitTimeFix());
            fixes.Add(new StationSelectFix());
            fixes.Add(new GuestAppearanceFix());
            fixes.Add(new RadiofyHoverFix());
            fixes.Add(new CollaboratorEditingFix());
            fixes.Add(new PublicConcertVenueFix());
            fixes.Add(new SubscriberAwardFix());
            fixes.Add(new OverdueEventFix());
            fixes.Add(new MiniStoryKeyPointFix());
            return fixes;
        }

        // Loads the DLL into memory, so the file isn't kept open and can be overwritten later.
        private static AssemblyDefinition ReadAssembly(string inputPath)
        {
            // The Unity DLLs next to the game DLL are needed to resolve its references.
            DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(inputPath)));

            ReaderParameters readerParameters = new ReaderParameters();
            readerParameters.AssemblyResolver = resolver;
            readerParameters.ReadingMode = ReadingMode.Immediate;

            try
            {
                MemoryStream inputStream = new MemoryStream(File.ReadAllBytes(inputPath));
                return AssemblyDefinition.ReadAssembly(inputStream, readerParameters);
            }
            catch (Exception e)
            {
                Console.WriteLine("[failed]  Could not read " + inputPath + ": " + e.Message);
                Console.WriteLine("Run this on the DLL inside YoutubersLife_Data/Managed, so the Unity DLLs next to it can be found.");
                return null;
            }
        }

        // Returns how many fixes were applied, or -1 if one failed (then nothing should be written).
        private static int ApplyFixes(ModuleDefinition module)
        {
            int appliedCount = 0;
            foreach (IFix fix in AllFixes())
            {
                try
                {
                    bool changed = fix.Apply(module);
                    Console.WriteLine((changed ? "[applied] " : "[already] ") + fix.Name);
                    if (changed)
                    {
                        appliedCount++;
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine("[failed]  " + fix.Name + ": " + e.Message);
                    Console.WriteLine("Nothing was written. The game version may differ from the one these fixes were made for.");
                    return -1;
                }
            }
            return appliedCount;
        }

        // Builds the patched DLL in memory first, so a failed write can't leave a half-written file.
        // When patching in place, backs up the original to .bak (once).
        private static bool WriteAssembly(AssemblyDefinition assembly, string inputPath, string outputPath)
        {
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
                return false;
            }
            catch (UnauthorizedAccessException e)
            {
                Console.WriteLine("[failed]  Could not write " + outputPath + ": " + e.Message);
                Console.WriteLine("Nothing was changed.");
                return false;
            }

            Console.WriteLine("Wrote " + outputPath);
            return true;
        }
    }
}
