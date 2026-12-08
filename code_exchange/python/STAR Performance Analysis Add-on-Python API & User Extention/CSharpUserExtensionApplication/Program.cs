using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using ZOSAPI;

namespace CSharpUserExtensionApplication
{
    class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Find the installed version of OpticStudio
            bool isInitialized = ZOSAPI_NetHelper.ZOSAPI_Initializer.Initialize();
            // Note -- uncomment the following line to use a custom initialization path
            //bool isInitialized = ZOSAPI_NetHelper.ZOSAPI_Initializer.Initialize(@"C:\Program Files\OpticStudio\");
            if (isInitialized)
            {
                LogInfo("Found OpticStudio at: " + ZOSAPI_NetHelper.ZOSAPI_Initializer.GetZemaxDirectory());
            }
            else
            {
                HandleError("Failed to locate OpticStudio!");
                return;
            }
            
            BeginUserExtension();
        }
		private static readonly int[] XyzColumns = { 0, 1, 2 };
		// Both file kinds place their verification data starting at column 3
		// (Temperature: 1 column; Stress: 6 stress-tensor components).
		private const int VerifyColumnOffset = 3;
		private const int TemperatureVerifyColumnCount = 1;
		private const int StressVerifyColumnCount = 6;
		private const string TemperatureSuffix = "_Temperature";
		private const string StressSuffix = "_Stress";
		private const string OutputFileSuffix = "_Volumetric_Deformation";
		private const string CombinedOutputSuffix = "_Combined_Deformation";

		private static string FileDialog(string fileType, string extension, string title)
		{
			using var dialog = new OpenFileDialog
			{
				Title = title,
				Filter = $"{fileType} ({extension})|{extension}",
				CheckFileExists = true,
				Multiselect = false
			};

			return dialog.ShowDialog() == DialogResult.OK ? Path.GetFullPath(dialog.FileName) : dialog.FileName;
		}

		private static string FolderDialog(string description)
		{
			using var dialog = new FolderBrowserDialog
			{
				Description = description,
				ShowNewFolderButton = true
			};

			return dialog.ShowDialog() == DialogResult.OK ? dialog.SelectedPath : string.Empty;
		}

		private static List<string[]> ReadDataTxt(string filePath, char delimiter = '\t', int startingLine = 0)
		{
			var encodings = new[]
			{
				new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
				Encoding.GetEncoding(1200, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
				Encoding.GetEncoding(1252)
			};

			string[]? lines = null;
			Exception? lastError = null;

			foreach (Encoding encoding in encodings)
			{
				try
				{
					lines = File.ReadAllLines(filePath, encoding);
					break;
				}
				catch (Exception error) when (error is DecoderFallbackException || error is ArgumentException)
				{
					lastError = error;
				}
			}

			if (lines is null)
			{
				throw lastError ?? new InvalidOperationException("Unable to decode file with supported encodings");
			}

			var data = new List<string[]>();

			foreach (string rawLine in lines.Skip(startingLine))
			{
				// Strip inline "!" comments and skip whole-line comments / blank lines.
				string line = rawLine.TrimEnd('\r', '\n');
				int commentIndex = line.IndexOf('!');
				if (commentIndex >= 0)
				{
					line = line.Substring(0, commentIndex);
				}
				line = line.TrimEnd();
				if (line.Length == 0)
				{
					continue;
				}

				string[] splitLine = line.Split(delimiter);
				if (splitLine.Length != 1 || splitLine[0] != string.Empty)
				{
					data.Add(splitLine);
				}
			}

			return data;
		}

		private static string BuildOutputStem(string inputStem)
		{
			// Replace the LAST occurrence of "_Temperature" or "_Stress" with
			// "_Volumetric_Deformation", preserving anything that follows
			// (e.g. " - Copy", "_v2", etc.).
			foreach (string suffix in new[] { TemperatureSuffix, StressSuffix })
			{
				int idx = inputStem.LastIndexOf(suffix, StringComparison.OrdinalIgnoreCase);
				if (idx >= 0)
				{
					return inputStem.Substring(0, idx)
						+ OutputFileSuffix
						+ inputStem.Substring(idx + suffix.Length);
				}
			}

			return inputStem + OutputFileSuffix;
		}

		private static void SaveData(string outputPath, string header, IEnumerable<double[]> rows)
		{
			using var writer = new StreamWriter(outputPath, false, new UTF8Encoding(false));
			writer.WriteLine(header);

			foreach (double[] row in rows)
			{
				writer.WriteLine(string.Join("\t", row.Select(value => value.ToString("G17", CultureInfo.InvariantCulture))));
			}
		}

		// Returns the number of leading rows that look like text headers (e.g. "X Y Z T")
		// by checking whether the first XYZ column of each row parses as a number.
		private static int DetectHeaderRows(List<string[]> rows, int columnOffset)
		{
			int firstColumn = columnOffset + XyzColumns[0];
			int headerCount = 0;
			while (headerCount < rows.Count
				&& rows[headerCount].Length > firstColumn
				&& !double.TryParse(rows[headerCount][firstColumn], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
			{
				headerCount++;
			}
			return headerCount;
		}

		private static void ExitWithError(string message, int exitCode)
		{
			Console.Error.WriteLine(message);
			System.Environment.Exit(exitCode);
		}

        static void BeginUserExtension()
        {
            // Create the initial connection class
            ZOSAPI_Connection TheConnection = new ZOSAPI_Connection();

            // Attempt to connect to the existing OpticStudio instance
            IZOSAPI_Application TheApplication = null;
            try
            {
                TheApplication = TheConnection.ConnectToApplication(); // this will throw an exception if not launched from OpticStudio
            }
            catch (Exception ex)
            {
                HandleError(ex.Message);
                return;
            }
            if (TheApplication == null)
            {
                HandleError("An unknown connection error occurred!");
                return;
            }
            if (TheApplication.Mode != ZOSAPI_Mode.Plugin)
            {
                HandleError("User plugin was started in the wrong mode: expected Plugin, found " + TheApplication.Mode.ToString());
                return;
            }
			
            // Chech the connection status
            if (!TheApplication.IsValidLicenseForAPI)
            {
                HandleError("Failed to connect to OpticStudio: " + TheApplication.LicenseStatus);
                return;
            }

            TheApplication.ProgressPercent = 0;
            TheApplication.ProgressMessage = "Running Extension...";

            IOpticalSystem TheSystem = TheApplication.PrimarySystem;
			if (!TheApplication.TerminateRequested) // This will be 'true' if the user clicks on the Cancel button
            {
			// Add your custom code here...

				// Determine starting folder from current ZOS file location (if saved)
				string initialFolder = string.Empty;
				try
				{
					string? systemFile = TheSystem?.SystemFile;
					if (!string.IsNullOrEmpty(systemFile))
					{
						string? dir = Path.GetDirectoryName(systemFile);
						if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
						{
							initialFolder = dir;
						}
					}
				}
				catch { /* ignore - just use empty fallback */ }

				// Step 0: Pick the operation mode.
				OperationMode mode;
				using (var modeDialog = new ModeSelectionDialog())
				{
					if (modeDialog.ShowDialog() != DialogResult.OK)
					{
						FinishUserExtension(TheApplication);
						return;
					}
					mode = modeDialog.SelectedMode;
				}

				if (mode == OperationMode.CombineDeformations)
				{
					RunCombineMode(initialFolder);
				}
				else
				{
					RunExtractMode(initialFolder);
				}
            }
			
			
			// Clean up
            FinishUserExtension(TheApplication);
        }

		static void RunExtractMode(string initialFolder)
		{
				// Step 1: Show file/folder selection dialog
				List<FilePair> pairs;
				string outputFolder;
				using (var selectPairs = new SelectFilePairsDialog(initialFolder))
				{
					if (selectPairs.ShowDialog() != DialogResult.OK)
					{
						return;
					}
					pairs = selectPairs.SelectedPairs;
					outputFolder = selectPairs.OutputFolder;
				}

				if (pairs.Count == 0)
				{
					return;
				}

				// Step 2: Process each selected pair
				int successCount = 0;
				foreach (var pair in pairs)
				{
					List<string[]> txtData1 = ReadDataTxt(pair.UndeformedPath);
					int lines1 = txtData1.Count;
					int lineStartFile1 = DetectHeaderRows(txtData1, 0);
					int columnStartFile1 = 0;

					List<string[]> txtData2 = ReadDataTxt(pair.DeformedPath);
					int lines2 = txtData2.Count;
					int lineStartFile2 = DetectHeaderRows(txtData2, 0);
					int columnStartFile2 = 0;

					bool isSameNumberOfLines = lines1 - lineStartFile1 == lines2 - lineStartFile2;
					bool isSameNumberOfColumns = txtData1[lineStartFile1].Length == txtData2[lineStartFile2].Length;

					using (var confirm = new ConfirmCombineDialog(
						pair.UndeformedPath, pair.DeformedPath,
						txtData1, txtData2,
						lines1, lines2,
						lineStartFile1, lineStartFile2,
						isSameNumberOfColumns, isSameNumberOfLines))
					{
						if (confirm.ShowDialog() != DialogResult.OK)
						{
							continue; // Skip this pair
						}
						columnStartFile1 = confirm.ColumnStartFile1;
						columnStartFile2 = confirm.ColumnStartFile2;
					}

					var dataFeaNew = new List<double[]>();

					if (isSameNumberOfLines)
					{
						int verifyCount = pair.VerifyColumnCount;
						bool isSameVerifyValues = Enumerable.Range(0, lines1 - lineStartFile1).All(i =>
							Enumerable.Range(0, verifyCount).All(k =>
								txtData1[i + lineStartFile1][columnStartFile1 + VerifyColumnOffset + k] ==
								txtData2[i + lineStartFile2][columnStartFile2 + VerifyColumnOffset + k]));

						if (isSameVerifyValues)
						{
							for (int i = 0; i < lines1 - lineStartFile1; i++)
							{
								var positions = new List<double>(3);
								var deformations = new List<double>(3);

								foreach (int j in XyzColumns)
								{
									string pos = txtData1[i + lineStartFile1][j + columnStartFile1];
									string posDef = txtData2[i + lineStartFile2][j + columnStartFile2];
									double posValue = double.Parse(pos, CultureInfo.InvariantCulture);
									double posDefValue = double.Parse(posDef, CultureInfo.InvariantCulture);

									positions.Add(posValue);
									deformations.Add(posDefValue - posValue);
								}

								dataFeaNew.Add(positions.Concat(deformations).ToArray());
							}
						}
						else
						{
							MessageBox.Show(
								pair.KindLabel + " values did not match (or the order is different) for:\n\n" + pair.UndeformedPath,
								pair.KindLabel + " mismatch",
								MessageBoxButtons.OK,
								MessageBoxIcon.Warning);
							continue;
						}
					}

					string header =
						"! The deformation values in this file were generated by subtracting the undeformed node locations from the deformed ones in those two files:\n" +
						"! " + pair.UndeformedPath + "\n" +
						"! " + pair.DeformedPath + "\n" +
						"X\tY\tZ\tdX\tdY\tdZ";

					string outputStem = BuildOutputStem(Path.GetFileNameWithoutExtension(pair.UndeformedPath));
					string targetFolder = !string.IsNullOrEmpty(outputFolder)
						? outputFolder
						: (Path.GetDirectoryName(pair.UndeformedPath) ?? string.Empty);
					string ext = Path.GetExtension(pair.UndeformedPath);

					// Offer to rename the output file. If the stem contains a "Surface_XX"
					// token, the user can supply an object number to replace it with "Object_YY".
					var renameAction = PromptRenameStem(ref outputStem);
					if (renameAction == RenameAction.Skip)
					{
						continue; // User chose to skip this file - don't write output.
					}

					string newFeaPath = Path.Combine(targetFolder, outputStem + ext);

					SaveData(newFeaPath, header, dataFeaNew);
					Console.WriteLine("Export successful " + newFeaPath);
					successCount++;
				}

				if (successCount > 0)
				{
					MessageBox.Show(
						string.Format(CultureInfo.InvariantCulture, "Processing complete. {0} file(s) exported.", successCount),
						"All done",
						MessageBoxButtons.OK,
						MessageBoxIcon.Information);
				}
		}

		static void RunCombineMode(string initialFolder)
		{
			// Step 1: Show group-selection dialog.
			List<DeformationGroup> groups;
			string outputFolder;
			using (var dialog = new SelectDeformationGroupsDialog(initialFolder))
			{
				if (dialog.ShowDialog() != DialogResult.OK)
				{
					return;
				}
				groups = dialog.Groups;
				outputFolder = dialog.OutputFolder;
			}

			if (groups.Count == 0)
			{
				return;
			}

			// Step 2: For each group, concatenate the data rows into a single output file.
			int successCount = 0;

			foreach (var group in groups)
			{
				if (group.Files.Count == 0)
				{
					continue;
				}

				// Single-file groups represent standalone elements - shown in the UI for context
				// but no combined output is needed. Skip them here.
				if (group.Files.Count == 1)
				{
					Console.WriteLine("Skipping single-file group (no combination needed): " + group.Files[0]);
					continue;
				}

				// First pass: read all files and determine the column count.
				// If every file has >= 7 columns we preserve the weight column; otherwise
				// we drop it (only 6 columns: X Y Z dX dY dZ).
				var perFileRows = new List<List<string[]>>(group.Files.Count);
				bool anyFailed = false;
				bool allHaveWeights = true;

				foreach (var filePath in group.Files)
				{
					List<string[]> rawRows;
					try
					{
						rawRows = ReadDataTxt(filePath);
					}
					catch (Exception ex)
					{
						MessageBox.Show(
							"Failed to read:\n" + filePath + "\n\n" + ex.Message,
							"Read error",
							MessageBoxButtons.OK,
							MessageBoxIcon.Warning);
						anyFailed = true;
						break;
					}

					perFileRows.Add(rawRows);

					// Check the first data row's column count to decide weight support.
					int headerRows = DetectHeaderRows(rawRows, 0);
					if (headerRows >= rawRows.Count || rawRows[headerRows].Length < 7)
					{
						allHaveWeights = false;
					}
				}

				if (anyFailed)
				{
					continue;
				}

				int outputColumnCount = allHaveWeights ? 7 : 6;
				var mergedRows = new List<double[]>();

				for (int fi = 0; fi < group.Files.Count; fi++)
				{
					var rawRows = perFileRows[fi];
					int headerRows = DetectHeaderRows(rawRows, 0);
					for (int i = headerRows; i < rawRows.Count; i++)
					{
						var row = rawRows[i];
						if (row.Length < outputColumnCount)
						{
							continue; // skip malformed rows
						}
						var values = new double[outputColumnCount];
						bool parseOk = true;
						for (int c = 0; c < outputColumnCount; c++)
						{
							if (!double.TryParse(row[c], NumberStyles.Float, CultureInfo.InvariantCulture, out values[c]))
							{
								parseOk = false;
								break;
							}
						}
						if (parseOk)
						{
							mergedRows.Add(values);
						}
					}
				}

				if (mergedRows.Count == 0)
				{
					continue;
				}

				// Build the output header listing the source files.
				string columnHeader = allHaveWeights
					? "X\tY\tZ\tdX\tdY\tdZ\tWeight"
					: "X\tY\tZ\tdX\tdY\tdZ";

				var sb = new StringBuilder();
				sb.AppendLine("! Combined surface deformation file. Source files (concatenated in order):");
				foreach (var f in group.Files)
				{
					sb.AppendLine("! " + f);
				}
				if (!allHaveWeights)
				{
					sb.AppendLine("! Weight column dropped: at least one source file did not contain weights.");
				}
				sb.Append(columnHeader);
				string header = sb.ToString();

				string outputStem = group.OutputStem;
				var renameAction = PromptRenameStem(ref outputStem);
				if (renameAction == RenameAction.Skip)
				{
					continue;
				}

				string targetFolder = !string.IsNullOrEmpty(outputFolder)
					? outputFolder
					: (Path.GetDirectoryName(group.Files[0]) ?? string.Empty);
				string ext = Path.GetExtension(group.Files[0]);
				if (string.IsNullOrEmpty(ext)) { ext = ".txt"; }

				string outputPath = Path.Combine(targetFolder, outputStem + ext);
				SaveData(outputPath, header, mergedRows);
				Console.WriteLine("Combined output written: " + outputPath);
				successCount++;
			}

			if (successCount > 0)
			{
				MessageBox.Show(
					string.Format(CultureInfo.InvariantCulture, "Combining complete. {0} file(s) written.", successCount),
					"All done",
					MessageBoxButtons.OK,
					MessageBoxIcon.Information);
			}
		}
		
		static void FinishUserExtension(IZOSAPI_Application TheApplication)
		{
            // Note - OpticStudio will stay in User Extension mode until this application exits
			if (TheApplication != null)
			{
                TheApplication.ProgressMessage = "Complete";
                TheApplication.ProgressPercent = 100;
			}
		}

        static void LogInfo(string message)
        {
            // TODO - add custom logging
            Console.WriteLine(message);
        }

        static void HandleError(string errorMessage)
        {
            // TODO - add custom error handling
            throw new Exception(errorMessage);
        }

		// Regex matching "Surface_" followed by one or more digits (case-insensitive).
		private static readonly System.Text.RegularExpressions.Regex SurfaceTokenRegex =
			new System.Text.RegularExpressions.Regex(@"Surface_\d+",
				System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

		internal static bool SurfaceTokenRegexIsMatch(string input) => SurfaceTokenRegex.IsMatch(input);
		internal static string SurfaceTokenReplace(string input, string replacement) => SurfaceTokenRegex.Replace(input, replacement, 1);

		// Return value of PromptRenameStem, indicating what to do with the output file.
		private enum RenameAction { KeepOrRename, Skip }

		// Ask the user whether to rename the output file. If they provide an object
		// number, replace any "Surface_XX" token in the stem with "Object_YY" (zero-padded to 2 digits).
		// Returns the (possibly modified) stem via 'outputStem' and the chosen action.
		private static RenameAction PromptRenameStem(ref string outputStem)
		{
			using (var dialog = new RenameOutputDialog(outputStem))
			{
				var result = dialog.ShowDialog();

				if (result == DialogResult.Abort)
				{
					return RenameAction.Skip;
				}

				if (result != DialogResult.OK || !dialog.ObjectNumber.HasValue)
				{
					return RenameAction.KeepOrRename; // keep original stem
				}

				string objectToken = "Object_" + dialog.ObjectNumber.Value.ToString("D2", CultureInfo.InvariantCulture);

				if (SurfaceTokenRegex.IsMatch(outputStem))
				{
					outputStem = SurfaceTokenRegex.Replace(outputStem, objectToken, 1);
				}
				else
				{
					// No Surface_XX token found - prepend the object token to the stem.
					outputStem = objectToken + "_" + outputStem;
				}

				return RenameAction.KeepOrRename;
			}
		}

		internal static List<FilePair> FindFilePairs(string folderPath)
		{
			var pairs = new List<FilePair>();
			if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
			{
				return pairs;
			}

			var suffixes = new[] { TemperatureSuffix, StressSuffix };
			var kindsArr = new[] { FileKind.Temperature, FileKind.Stress };

			// Track which base stems (filename minus suffix) have already been added.
			// Iterating Stress first so that when both a Stress and Temperature pair
			// exist for the same surface, only the Stress pair is kept.
			var seenStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			for (int s = suffixes.Length - 1; s >= 0; s--)
			{
				string suffix = suffixes[s];
				FileKind kind = kindsArr[s];

				var allFiles = Directory.GetFiles(folderPath, "*" + suffix + "*", SearchOption.TopDirectoryOnly);
				foreach (var file in allFiles)
				{
					string name = Path.GetFileNameWithoutExtension(file);

					// Skip deformed files; they'll be picked up as the counterpart
					if (name.IndexOf("_deformed", StringComparison.OrdinalIgnoreCase) >= 0)
					{
						continue;
					}

					// Base stem = filename with the last occurrence of the suffix removed.
					int suffixIdx = name.LastIndexOf(suffix, StringComparison.OrdinalIgnoreCase);
					string baseStem = suffixIdx >= 0
						? name.Substring(0, suffixIdx) + name.Substring(suffixIdx + suffix.Length)
						: name;

					if (!seenStems.Add(baseStem))
					{
						// A pair for this surface was already added (from Stress). Skip the
						// Temperature counterpart to avoid duplicates.
						continue;
					}

					// Deformed counterpart: same filename + "_deformed" + extension
					string ext = Path.GetExtension(file);
					string deformedPath = Path.Combine(folderPath, name + "_deformed" + ext);

					if (File.Exists(deformedPath))
					{
						pairs.Add(new FilePair
						{
							UndeformedPath = file,
							DeformedPath = deformedPath,
							Kind = kind
						});
					}
				}
			}

			return pairs;
		}

		// Infer the file kind (Temperature vs Stress) from a filename.
		// Defaults to Temperature when neither marker is present (e.g. custom pairs).
		internal static FileKind DetectFileKind(string filePath)
		{
			string name = Path.GetFileNameWithoutExtension(filePath);
			if (name.IndexOf(StressSuffix, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return FileKind.Stress;
			}
			return FileKind.Temperature;
		}

		private const string DeformationSuffix = "_Deformation";
		private static readonly System.Text.RegularExpressions.Regex SurfaceNumberRegex =
			new System.Text.RegularExpressions.Regex(@"Surface_(\d+)",
				System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

		// Scan a folder for deformation files and auto-group front + back surface pairs.
		// A front surface is one that also has Temperature/Stress files in the folder;
		// a back surface has only a deformation file and typically follows the front number.
		internal static List<DeformationGroup> FindDeformationGroups(string folderPath)
		{
			var groups = new List<DeformationGroup>();
			if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
			{
				return groups;
			}

			// Collect deformation files, excluding *_Volumetric_Deformation* (previously extracted outputs),
			// *_Combined_Deformation* (previously combined outputs), and *_deformed.txt (pair counterparts).
			var deformationFiles = new List<string>();
			foreach (var file in Directory.GetFiles(folderPath, "*" + DeformationSuffix + "*", SearchOption.TopDirectoryOnly))
			{
				string nm = Path.GetFileNameWithoutExtension(file);
				if (nm.IndexOf(OutputFileSuffix, StringComparison.OrdinalIgnoreCase) >= 0) continue;
				if (nm.IndexOf(CombinedOutputSuffix, StringComparison.OrdinalIgnoreCase) >= 0) continue;
				if (nm.IndexOf("_deformed", StringComparison.OrdinalIgnoreCase) >= 0) continue;
				deformationFiles.Add(file);
			}

			if (deformationFiles.Count == 0)
			{
				return groups;
			}

			// Build a lookup: surface number -> deformation file path (if the filename contains Surface_XX).
			var bySurface = new SortedDictionary<int, string>();
			var unnumbered = new List<string>();
			foreach (var file in deformationFiles)
			{
				string nm = Path.GetFileNameWithoutExtension(file);
				var m = SurfaceNumberRegex.Match(nm);
				if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int num))
				{
					bySurface[num] = file;
				}
				else
				{
					unnumbered.Add(file);
				}
			}

			// A surface number is a "front" if the folder also contains a Temperature or Stress file
			// with the same Surface_XX token.
			bool HasTempOrStress(int surfaceNumber)
			{
				string token = "Surface_" + surfaceNumber.ToString("D2", CultureInfo.InvariantCulture);
				string tokenAlt = "Surface_" + surfaceNumber.ToString(CultureInfo.InvariantCulture);
				var candidates = new[]
				{
					"*" + token + TemperatureSuffix + "*",
					"*" + tokenAlt + TemperatureSuffix + "*",
					"*" + token + StressSuffix + "*",
					"*" + tokenAlt + StressSuffix + "*"
				};
				foreach (var pattern in candidates)
				{
					if (Directory.GetFiles(folderPath, pattern, SearchOption.TopDirectoryOnly).Length > 0)
					{
						return true;
					}
				}
				return false;
			}

			// Walk surface numbers in order. Each front starts a new group. The FIRST
			// back surface (no Temperature/Stress) immediately after a front attaches to
			// that group. Any further backs (or backs that appear before any front) form
			// their own single-file groups — those represent single-surface elements and
			// are shown in the UI for context but skipped during file generation.
			DeformationGroup? currentFront = null;
			foreach (var kvp in bySurface)
			{
				int surfNum = kvp.Key;
				string filePath = kvp.Value;
				bool isFront = HasTempOrStress(surfNum);

				if (isFront)
				{
					currentFront = new DeformationGroup
					{
						OutputStem = "Surface_" + surfNum.ToString("D2", CultureInfo.InvariantCulture) + CombinedOutputSuffix,
						Files = new List<string> { filePath }
					};
					groups.Add(currentFront);
				}
				else if (currentFront != null)
				{
					// Attach as the back surface of the current front, then close the group
					// so the next back becomes its own solo group.
					currentFront.Files.Add(filePath);
					currentFront = null;
				}
				else
				{
					// Standalone back / single-surface element - own group, skipped when generating.
					var solo = new DeformationGroup
					{
						OutputStem = "Surface_" + surfNum.ToString("D2", CultureInfo.InvariantCulture) + CombinedOutputSuffix,
						Files = new List<string> { filePath }
					};
					groups.Add(solo);
				}
			}

			// Unnumbered deformation files each get their own group.
			foreach (var file in unnumbered)
			{
				string stem = Path.GetFileNameWithoutExtension(file);
				int dIdx = stem.LastIndexOf(DeformationSuffix, StringComparison.OrdinalIgnoreCase);
				string outStem = dIdx >= 0
					? stem.Substring(0, dIdx) + CombinedOutputSuffix
					: stem + CombinedOutputSuffix;
				groups.Add(new DeformationGroup
				{
					OutputStem = outStem,
					Files = new List<string> { file }
				});
			}

			return groups;
		}

		// Given any single file path (undeformed or deformed), return a complete FilePair if both exist
		internal static FilePair? TryBuildPairFromFile(string filePath)
		{
			if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
			{
				return null;
			}

			string dir = Path.GetDirectoryName(filePath) ?? string.Empty;
			string name = Path.GetFileNameWithoutExtension(filePath);
			string ext = Path.GetExtension(filePath);

			string undeformedPath;
			string deformedPath;

			if (name.IndexOf("_deformed", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				// User picked the deformed file -> undeformed = name without "_deformed"
				deformedPath = filePath;
				int idx = name.LastIndexOf("_deformed", StringComparison.OrdinalIgnoreCase);
				string undeformedName = name.Substring(0, idx) + name.Substring(idx + "_deformed".Length);
				undeformedPath = Path.Combine(dir, undeformedName + ext);
			}
			else
			{
				// User picked the undeformed file
				undeformedPath = filePath;
				deformedPath = Path.Combine(dir, name + "_deformed" + ext);
			}

			if (File.Exists(undeformedPath) && File.Exists(deformedPath))
			{
				return new FilePair
				{
					UndeformedPath = undeformedPath,
					DeformedPath = deformedPath,
					Kind = DetectFileKind(undeformedPath)
				};
			}

			return null;
		}

    }

	internal enum FileKind
	{
		Temperature,
		Stress
	}

	internal sealed class FilePair
	{
		public string UndeformedPath { get; set; } = string.Empty;
		public string DeformedPath { get; set; } = string.Empty;
		public FileKind Kind { get; set; } = FileKind.Temperature;

		public int VerifyColumnCount => Kind == FileKind.Stress ? 6 : 1;
		public string KindLabel => Kind == FileKind.Stress ? "Stress" : "Temperature";
	}

	internal enum OperationMode
	{
		ExtractVolumetric,
		CombineDeformations
	}

	// Represents one output file produced by concatenating one or more surface
	// deformation input files.
	internal sealed class DeformationGroup
	{
		public string OutputStem { get; set; } = string.Empty;
		public List<string> Files { get; set; } = new List<string>();
	}

	// Startup dialog: pick between volumetric extraction and deformation combining.
	internal sealed class ModeSelectionDialog : Form
	{
		private readonly RadioButton _extractRadio;
		private readonly RadioButton _combineRadio;

		public OperationMode SelectedMode =>
			_combineRadio.Checked ? OperationMode.CombineDeformations : OperationMode.ExtractVolumetric;

		public ModeSelectionDialog()
		{
			Text = "STAR Deformation Tool";
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MinimizeBox = false;
			MaximizeBox = false;
			StartPosition = FormStartPosition.CenterScreen;
			ClientSize = new System.Drawing.Size(520, 220);
			Font = new System.Drawing.Font("Segoe UI", 9F);

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				Padding = new Padding(14)
			};
			Controls.Add(layout);

			layout.Controls.Add(new Label
			{
				Text = "Choose an operation:",
				AutoSize = true,
				Dock = DockStyle.Top,
				Font = new System.Drawing.Font("Segoe UI", 9.5F, System.Drawing.FontStyle.Bold),
				Margin = new Padding(0, 0, 0, 8)
			});

			_extractRadio = new RadioButton
			{
				Text = "Extract volumetric deformation (from Temperature or Stress file pairs)",
				AutoSize = true,
				Checked = true,
				Dock = DockStyle.Top,
				Margin = new Padding(0, 0, 0, 6)
			};
			layout.Controls.Add(_extractRadio);

			_combineRadio = new RadioButton
			{
				Text = "Combine surface deformation files into a single output (front + back surfaces)",
				AutoSize = true,
				Dock = DockStyle.Top,
				Margin = new Padding(0, 0, 0, 6)
			};
			layout.Controls.Add(_combineRadio);

			var buttonPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Bottom,
				FlowDirection = FlowDirection.RightToLeft,
				Height = 44,
				Padding = new Padding(0, 8, 0, 0)
			};
			var okBtn = new Button { Text = "Continue", DialogResult = DialogResult.OK, Width = 100, Height = 30 };
			var cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
			buttonPanel.Controls.Add(okBtn);
			buttonPanel.Controls.Add(cancelBtn);
			Controls.Add(buttonPanel);

			AcceptButton = okBtn;
			CancelButton = cancelBtn;
		}
	}

	// Dialog for the "combine" mode. Users can auto-detect groups from a folder,
	// add files individually, create new groups, move files between groups, etc.
	internal sealed class SelectDeformationGroupsDialog : Form
	{
		private readonly TreeView _tree;
		private readonly Label _statusLabel;
		private readonly List<DeformationGroup> _groups = new List<DeformationGroup>();
		private string _lastFolder = string.Empty;
		private int _newGroupCounter = 1;

		public List<DeformationGroup> Groups { get; private set; } = new List<DeformationGroup>();
		public string OutputFolder { get; private set; } = string.Empty;

		public SelectDeformationGroupsDialog(string initialFolder)
		{
			_lastFolder = initialFolder ?? string.Empty;
			Text = "Combine Surface Deformation Files";
			FormBorderStyle = FormBorderStyle.Sizable;
			MinimizeBox = false;
			MaximizeBox = true;
			StartPosition = FormStartPosition.CenterScreen;
			ClientSize = new System.Drawing.Size(820, 540);
			MinimumSize = new System.Drawing.Size(640, 400);
			Font = new System.Drawing.Font("Segoe UI", 9F);

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 4,
				Padding = new Padding(12)
			};
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			Controls.Add(layout);

			// Row 0: source + edit buttons
			var buttons = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				AutoSize = true,
				FlowDirection = FlowDirection.LeftToRight,
				Padding = new Padding(0, 0, 0, 6)
			};
			var folderBtn = new Button { Text = "Browse Folder...", Width = 130, Height = 28 };
			var filesBtn = new Button { Text = "Add Files...", Width = 110, Height = 28 };
			var newGroupBtn = new Button { Text = "New Group", Width = 100, Height = 28 };
			var moveBtn = new Button { Text = "Move to Group...", Width = 130, Height = 28 };
			var removeBtn = new Button { Text = "Remove", Width = 90, Height = 28 };
			var renameBtn = new Button { Text = "Rename Group", Width = 120, Height = 28 };
			buttons.Controls.Add(folderBtn);
			buttons.Controls.Add(filesBtn);
			buttons.Controls.Add(newGroupBtn);
			buttons.Controls.Add(moveBtn);
			buttons.Controls.Add(removeBtn);
			buttons.Controls.Add(renameBtn);
			layout.Controls.Add(buttons, 0, 0);

			// Row 1: status label
			_statusLabel = new Label
			{
				Text = "No groups yet. Use 'Browse Folder...' to auto-detect front + back pairs, or 'Add Files...'.",
				AutoSize = true,
				Dock = DockStyle.Top,
				Padding = new Padding(0, 0, 0, 6)
			};
			layout.Controls.Add(_statusLabel, 0, 1);

			// Row 2: tree of groups + files
			_tree = new TreeView
			{
				Dock = DockStyle.Fill,
				HideSelection = false,
				ShowRootLines = true,
				Font = new System.Drawing.Font("Segoe UI", 9F)
			};
			layout.Controls.Add(_tree, 0, 2);

			// Row 3: OK / Cancel
			var bottomPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Bottom,
				FlowDirection = FlowDirection.RightToLeft,
				Height = 44,
				Padding = new Padding(0, 8, 0, 0)
			};
			var processBtn = new Button { Text = "Combine", DialogResult = DialogResult.OK, Width = 110, Height = 30 };
			var cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 100, Height = 30 };
			bottomPanel.Controls.Add(processBtn);
			bottomPanel.Controls.Add(cancelBtn);
			layout.Controls.Add(bottomPanel, 0, 3);

			AcceptButton = processBtn;
			CancelButton = cancelBtn;

			// Wire up events
			folderBtn.Click += (s, e) => BrowseFolder();
			filesBtn.Click += (s, e) => AddFiles();
			newGroupBtn.Click += (s, e) => NewGroup();
			moveBtn.Click += (s, e) => MoveSelectedToGroup();
			removeBtn.Click += (s, e) => RemoveSelection();
			renameBtn.Click += (s, e) => RenameSelectedGroup();

			FormClosing += (s, e) =>
			{
				if (DialogResult == DialogResult.OK)
				{
					// Drop empty groups from the result.
					Groups = _groups.Where(g => g.Files.Count > 0).ToList();
					if (Groups.Count == 0)
					{
						MessageBox.Show(
							"No non-empty groups to process. Add files or click Cancel.",
							"Nothing to combine",
							MessageBoxButtons.OK,
							MessageBoxIcon.Warning);
						e.Cancel = true;
						return;
					}
					// Warn if no multi-file groups exist - nothing would be written.
					if (!Groups.Any(g => g.Files.Count >= 2))
					{
						var res = MessageBox.Show(
							"All groups contain only one file. Single-file groups are skipped during file generation " +
							"(no combination is needed for a single surface).\n\nContinue anyway?",
							"All groups are single-file",
							MessageBoxButtons.OKCancel,
							MessageBoxIcon.Question);
						if (res != DialogResult.OK)
						{
							e.Cancel = true;
							return;
						}
					}
					OutputFolder = _lastFolder;
				}
			};
		}

		private void RefreshTree()
		{
			_tree.BeginUpdate();
			_tree.Nodes.Clear();
			foreach (var group in _groups)
			{
				string suffix = group.Files.Count == 1
					? "  (1 file - will be skipped, no combination needed)"
					: "  (" + group.Files.Count + " files)";
				var groupNode = new TreeNode(group.OutputStem + suffix)
				{
					Tag = group
				};
				if (group.Files.Count == 1)
				{
					groupNode.ForeColor = System.Drawing.Color.Gray;
				}
				foreach (var file in group.Files)
				{
					var fileNode = new TreeNode(Path.GetFileName(file)) { Tag = file };
					groupNode.Nodes.Add(fileNode);
				}
				groupNode.Expand();
				_tree.Nodes.Add(groupNode);
			}
			_tree.EndUpdate();

			if (_groups.Count == 0)
			{
				_statusLabel.Text = "No groups yet. Use 'Browse Folder...' to auto-detect front + back pairs, or 'Add Files...'.";
			}
			else
			{
				int totalFiles = _groups.Sum(g => g.Files.Count);
				string folderInfo = string.IsNullOrEmpty(_lastFolder) ? string.Empty : "  (folder: " + _lastFolder + ")";
				_statusLabel.Text = string.Format(CultureInfo.InvariantCulture,
					"{0} group(s) with {1} file(s) total.{2}",
					_groups.Count, totalFiles, folderInfo);
			}
		}

		private void BrowseFolder()
		{
			using (var dialog = new FolderBrowserDialog
			{
				Description = "Select folder containing *_Deformation*.txt files",
				ShowNewFolderButton = false,
				SelectedPath = (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder)) ? _lastFolder : string.Empty
			})
			{
				if (dialog.ShowDialog(this) != DialogResult.OK) return;

				_lastFolder = dialog.SelectedPath;
				var detected = Program.FindDeformationGroups(dialog.SelectedPath);

				if (detected.Count == 0)
				{
					MessageBox.Show(this,
						"No matching deformation files were found in:\n\n" + dialog.SelectedPath,
						"No files found",
						MessageBoxButtons.OK,
						MessageBoxIcon.Warning);
					RefreshTree();
					return;
				}

				// De-dupe against existing groups by file path.
				var existingPaths = new HashSet<string>(
					_groups.SelectMany(g => g.Files),
					StringComparer.OrdinalIgnoreCase);

				foreach (var g in detected)
				{
					g.Files = g.Files.Where(f => !existingPaths.Contains(f)).ToList();
					if (g.Files.Count > 0)
					{
						_groups.Add(g);
						foreach (var f in g.Files) existingPaths.Add(f);
					}
				}

				RefreshTree();
			}
		}

		private void AddFiles()
		{
			using (var dialog = new OpenFileDialog
			{
				Title = "Select surface deformation file(s)",
				Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
				Multiselect = true,
				CheckFileExists = true,
				InitialDirectory = (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder)) ? _lastFolder : string.Empty
			})
			{
				if (dialog.ShowDialog(this) != DialogResult.OK) return;

				// Find the target group: the currently selected group, or a new one.
				var target = GetSelectedGroup();
				if (target == null)
				{
					target = new DeformationGroup
					{
						OutputStem = "Combined_Group_" + _newGroupCounter.ToString("D2", CultureInfo.InvariantCulture) + OutputFileSuffix,
						Files = new List<string>()
					};
					_newGroupCounter++;
					_groups.Add(target);
				}

				var existingPaths = new HashSet<string>(
					_groups.SelectMany(g => g.Files),
					StringComparer.OrdinalIgnoreCase);

				foreach (var file in dialog.FileNames)
				{
					if (existingPaths.Contains(file)) continue;
					target.Files.Add(file);
					existingPaths.Add(file);
					_lastFolder = Path.GetDirectoryName(file) ?? _lastFolder;
				}

				RefreshTree();
			}
		}

		private const string OutputFileSuffix = "_Combined_Deformation";

		private void NewGroup()
		{
			string name = "Combined_Group_" + _newGroupCounter.ToString("D2", CultureInfo.InvariantCulture) + OutputFileSuffix;
			_newGroupCounter++;
			var group = new DeformationGroup { OutputStem = name, Files = new List<string>() };
			_groups.Add(group);
			RefreshTree();

			// Select the new group so subsequent Add Files goes into it.
			if (_tree.Nodes.Count > 0)
			{
				_tree.SelectedNode = _tree.Nodes[_tree.Nodes.Count - 1];
			}
		}

		private DeformationGroup? GetSelectedGroup()
		{
			var node = _tree.SelectedNode;
			if (node == null) return null;
			if (node.Tag is DeformationGroup g) return g;
			if (node.Parent?.Tag is DeformationGroup pg) return pg;
			return null;
		}

		private void MoveSelectedToGroup()
		{
			var node = _tree.SelectedNode;
			if (node == null || node.Tag is not string filePath)
			{
				MessageBox.Show(this, "Select a file (not a group) to move.", "Move to group",
					MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			// Build a small chooser dialog listing available groups.
			var currentGroup = node.Parent?.Tag as DeformationGroup;
			var otherGroups = _groups.Where(g => g != currentGroup).ToList();

			using (var chooser = new Form
			{
				Text = "Move to Group",
				FormBorderStyle = FormBorderStyle.FixedDialog,
				StartPosition = FormStartPosition.CenterParent,
				ClientSize = new System.Drawing.Size(420, 320),
				MinimizeBox = false,
				MaximizeBox = false,
				Font = new System.Drawing.Font("Segoe UI", 9F)
			})
			{
				var list = new ListBox { Dock = DockStyle.Fill, Font = new System.Drawing.Font("Segoe UI", 9F) };
				list.Items.Add("<< New Group >>");
				foreach (var g in otherGroups)
				{
					list.Items.Add(g.OutputStem + "  (" + g.Files.Count + " file(s))");
				}
				chooser.Controls.Add(list);

				var okBtn = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 30 };
				chooser.Controls.Add(okBtn);
				chooser.AcceptButton = okBtn;

				if (chooser.ShowDialog(this) != DialogResult.OK || list.SelectedIndex < 0) return;

				DeformationGroup destination;
				if (list.SelectedIndex == 0)
				{
					destination = new DeformationGroup
					{
						OutputStem = "Combined_Group_" + _newGroupCounter.ToString("D2", CultureInfo.InvariantCulture) + OutputFileSuffix,
						Files = new List<string>()
					};
					_newGroupCounter++;
					_groups.Add(destination);
				}
				else
				{
					destination = otherGroups[list.SelectedIndex - 1];
				}

				currentGroup?.Files.Remove(filePath);
				destination.Files.Add(filePath);
				RefreshTree();
			}
		}

		private void RemoveSelection()
		{
			var node = _tree.SelectedNode;
			if (node == null) return;

			if (node.Tag is DeformationGroup group)
			{
				_groups.Remove(group);
			}
			else if (node.Tag is string filePath && node.Parent?.Tag is DeformationGroup parentGroup)
			{
				parentGroup.Files.Remove(filePath);
			}

			RefreshTree();
		}

		private void RenameSelectedGroup()
		{
			var group = GetSelectedGroup();
			if (group == null)
			{
				MessageBox.Show(this, "Select a group to rename.", "Rename group",
					MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			using (var prompt = new Form
			{
				Text = "Rename Group",
				FormBorderStyle = FormBorderStyle.FixedDialog,
				StartPosition = FormStartPosition.CenterParent,
				ClientSize = new System.Drawing.Size(500, 120),
				MinimizeBox = false,
				MaximizeBox = false,
				Font = new System.Drawing.Font("Segoe UI", 9F)
			})
			{
				var label = new Label { Text = "Output filename stem:", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 10, 10, 0) };
				var textBox = new TextBox { Text = group.OutputStem, Dock = DockStyle.Top, Margin = new Padding(10) };
				var okBtn = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 30 };
				prompt.Controls.Add(textBox);
				prompt.Controls.Add(label);
				prompt.Controls.Add(okBtn);
				prompt.AcceptButton = okBtn;
				textBox.Select();

				if (prompt.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(textBox.Text))
				{
					group.OutputStem = textBox.Text.Trim();
					RefreshTree();
				}
			}
		}
	}

	// Small modal dialog offering to rename the output file by mapping a
	// sequential "Surface_XX" token to a non-sequential "Object_YY" number.
	internal sealed class RenameOutputDialog : Form
	{
		private readonly NumericUpDown _objectInput;
		private readonly CheckBox _renameCheck;
		private readonly Label _previewLabel;
		private readonly string _originalStem;

		public int? ObjectNumber { get; private set; }

		public RenameOutputDialog(string originalStem)
		{
			_originalStem = originalStem;
			Text = "Rename Output File?";
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MinimizeBox = false;
			MaximizeBox = false;
			StartPosition = FormStartPosition.CenterScreen;
			ClientSize = new System.Drawing.Size(520, 210);
			Font = new System.Drawing.Font("Segoe UI", 9F);

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 5,
				Padding = new Padding(12)
			};
			Controls.Add(layout);

			layout.Controls.Add(new Label
			{
				Text = "About to write output file:",
				AutoSize = true,
				Dock = DockStyle.Top
			});
			layout.Controls.Add(new Label
			{
				Text = originalStem,
				AutoSize = true,
				Dock = DockStyle.Top,
				Font = new System.Drawing.Font("Consolas", 9F),
				MaximumSize = new System.Drawing.Size(490, 0),
				Margin = new Padding(0, 0, 0, 8)
			});

			_renameCheck = new CheckBox
			{
				Text = "Rename by object number (replace 'Surface_XX' with 'Object_YY')",
				AutoSize = true,
				Dock = DockStyle.Top,
				Checked = false
			};
			layout.Controls.Add(_renameCheck);

			var inputPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				FlowDirection = FlowDirection.LeftToRight,
				Margin = new Padding(0, 4, 0, 4)
			};
			inputPanel.Controls.Add(new Label
			{
				Text = "Object number:",
				AutoSize = true,
				Margin = new Padding(0, 6, 6, 0)
			});
			_objectInput = new NumericUpDown
			{
				Minimum = 1,
				Maximum = 9999,
				Value = 1,
				Width = 80,
				Enabled = false
			};
			inputPanel.Controls.Add(_objectInput);
			layout.Controls.Add(inputPanel);

			_previewLabel = new Label
			{
				AutoSize = true,
				Dock = DockStyle.Top,
				ForeColor = System.Drawing.Color.DarkBlue,
				MaximumSize = new System.Drawing.Size(490, 0),
				Margin = new Padding(0, 4, 0, 0)
			};
			layout.Controls.Add(_previewLabel);

			var buttonPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Bottom,
				FlowDirection = FlowDirection.RightToLeft,
				Height = 40,
				Padding = new Padding(0, 6, 0, 0)
			};
			var okBtn = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90, Height = 28 };
			var skipBtn = new Button { Text = "Skip this file", DialogResult = DialogResult.Abort, Width = 110, Height = 28 };
			buttonPanel.Controls.Add(okBtn);
			buttonPanel.Controls.Add(skipBtn);
			Controls.Add(buttonPanel);

			AcceptButton = okBtn;
			// Closing the window with the X or Esc is treated as "OK, keep original".
			CancelButton = okBtn;

			_renameCheck.CheckedChanged += (s, e) =>
			{
				_objectInput.Enabled = _renameCheck.Checked;
				UpdatePreview();
			};
			_objectInput.ValueChanged += (s, e) => UpdatePreview();

			FormClosing += (s, e) =>
			{
				if (DialogResult == DialogResult.OK && _renameCheck.Checked)
				{
					ObjectNumber = (int)_objectInput.Value;
				}
			};

			UpdatePreview();
		}

		private void UpdatePreview()
		{
			if (!_renameCheck.Checked)
			{
				_previewLabel.Text = "Preview: " + _originalStem + " (unchanged)";
				return;
			}

			string objectToken = "Object_" + ((int)_objectInput.Value).ToString("D2", CultureInfo.InvariantCulture);
			string preview;
			if (Program.SurfaceTokenRegexIsMatch(_originalStem))
			{
				preview = Program.SurfaceTokenReplace(_originalStem, objectToken);
			}
			else
			{
				preview = objectToken + "_" + _originalStem;
			}
			_previewLabel.Text = "Preview: " + preview;
		}
	}

    internal sealed class SelectFilePairsDialog : Form
    {
        private readonly CheckedListBox _pairList;
        private readonly Label _sourceLabel;
        private readonly List<FilePair> _pairs = new List<FilePair>();
        private string _lastFolder = string.Empty;

        public List<FilePair> SelectedPairs { get; private set; } = new List<FilePair>();
        public string OutputFolder { get; private set; } = string.Empty;

        public SelectFilePairsDialog(string initialFolder)
        {
            _lastFolder = initialFolder ?? string.Empty;
            Text = "Select Temperature / Stress File Pairs";
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new System.Drawing.Size(780, 480);
            MinimumSize = new System.Drawing.Size(600, 360);
            Font = new System.Drawing.Font("Segoe UI", 9F);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(12)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            // Row 0: Source buttons
            var sourcePanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 0, 0, 6)
            };
            var folderBtn = new Button { Text = "Browse Folder...", Width = 130, Height = 28 };
            var filesBtn = new Button { Text = "Add Files...", Width = 110, Height = 28 };
            var customBtn = new Button { Text = "Add Custom Pair...", Width = 140, Height = 28 };
            var clearBtn = new Button { Text = "Clear", Width = 70, Height = 28 };
            sourcePanel.Controls.Add(folderBtn);
            sourcePanel.Controls.Add(filesBtn);
            sourcePanel.Controls.Add(customBtn);
            sourcePanel.Controls.Add(clearBtn);
            layout.Controls.Add(sourcePanel, 0, 0);

            // Row 1: Status label (folder path / file count)
            _sourceLabel = new Label
            {
                Text = "No files selected. Use 'Browse Folder...', 'Add Files...', or 'Add Custom Pair...' to begin.",
                AutoSize = true,
                Dock = DockStyle.Top,
                Padding = new Padding(0, 0, 0, 6)
            };
            layout.Controls.Add(_sourceLabel, 0, 1);

            // Row 2: List of detected pairs
            _pairList = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                CheckOnClick = true,
                Font = new System.Drawing.Font("Segoe UI", 9F),
                IntegralHeight = false
            };
            layout.Controls.Add(_pairList, 0, 2);

            // Row 3: OK / Cancel buttons
            var buttonPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Height = 44,
                Padding = new Padding(0, 8, 0, 0)
            };
            var processBtn = new Button { Text = "Process Selected", DialogResult = DialogResult.OK, Width = 140, Height = 30 };
            var cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 100, Height = 30 };
            buttonPanel.Controls.Add(processBtn);
            buttonPanel.Controls.Add(cancelBtn);
            layout.Controls.Add(buttonPanel, 0, 3);

            AcceptButton = processBtn;
            CancelButton = cancelBtn;

            // Wire up event handlers
            folderBtn.Click += (s, e) => BrowseFolder();
            filesBtn.Click += (s, e) => AddFiles();
            customBtn.Click += (s, e) => AddCustomPair();
            clearBtn.Click += (s, e) => ClearPairs();

            FormClosing += (s, e) =>
            {
                if (DialogResult == DialogResult.OK)
                {
                    SelectedPairs = new List<FilePair>();
                    for (int i = 0; i < _pairList.Items.Count; i++)
                    {
                        if (_pairList.GetItemChecked(i) && _pairList.Items[i] is ListBoxPair lbp)
                        {
                            SelectedPairs.Add(lbp.Pair);
                        }
                    }

                    if (SelectedPairs.Count == 0)
                    {
                        MessageBox.Show(
                            "No file pairs are checked. Check at least one pair or click Cancel.",
                            "No files selected",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        e.Cancel = true;
                        return;
                    }

                    OutputFolder = _lastFolder; // Default to last-browsed folder
                }
            };
        }

        private void BrowseFolder()
        {
            using (var dialog = new FolderBrowserDialog
            {
                Description = "Select folder containing *_Temperature*.txt files",
                ShowNewFolderButton = false,
                SelectedPath = (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder)) ? _lastFolder : string.Empty
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                _lastFolder = dialog.SelectedPath;
                var detected = Program.FindFilePairs(dialog.SelectedPath);

                if (detected.Count == 0)
                {
                    MessageBox.Show(
                        this,
                        "No matching temperature or stress file pairs found in:\n\n" + dialog.SelectedPath +
                        "\n\nExpected pattern: *_Temperature*.txt or *_Stress*.txt with matching *_deformed.txt counterpart.",
                        "No pairs found",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    UpdateSourceLabel();
                    return;
                }

                foreach (var pair in detected)
                {
                    AddPair(pair);
                }
                UpdateSourceLabel();
            }
        }

        private void AddFiles()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "Select temperature file(s) - undeformed or deformed",
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                Multiselect = true,
                CheckFileExists = true,
                InitialDirectory = (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder)) ? _lastFolder : string.Empty
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var unpaired = new List<string>();

                foreach (var file in dialog.FileNames)
                {
                    var pair = Program.TryBuildPairFromFile(file);
                    if (pair != null)
                    {
                        if (AddPair(pair))
                        {
                            _lastFolder = Path.GetDirectoryName(pair.UndeformedPath) ?? _lastFolder;
                        }
                    }
                    else
                    {
                        unpaired.Add(file);
                    }
                }

                // For files where no auto-pairing was possible, prompt for the counterpart
                foreach (var file in unpaired)
                {
                    PromptForCounterpart(file);
                }

                UpdateSourceLabel();
            }
        }

        // When a file's counterpart can't be auto-detected, ask the user to pick it manually
        private void PromptForCounterpart(string filePath)
        {
            string name = Path.GetFileName(filePath);
            bool looksDeformed = name.IndexOf("_deformed", StringComparison.OrdinalIgnoreCase) >= 0;
            string role = looksDeformed ? "undeformed" : "deformed";

            var result = MessageBox.Show(
                this,
                string.Format(CultureInfo.InvariantCulture,
                    "No '{0}' counterpart was auto-detected for:\n\n{1}\n\nWould you like to pick it manually?",
                    role, name),
                "Counterpart not found",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (result != DialogResult.Yes)
            {
                return;
            }

            string startDir = Path.GetDirectoryName(filePath) ?? _lastFolder;
            using (var picker = new OpenFileDialog
            {
                Title = "Select the " + role + " file for: " + name,
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                Multiselect = false,
                CheckFileExists = true,
                InitialDirectory = (!string.IsNullOrEmpty(startDir) && Directory.Exists(startDir)) ? startDir : string.Empty
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                FilePair pair = looksDeformed
                    ? new FilePair { UndeformedPath = picker.FileName, DeformedPath = filePath }
                    : new FilePair { UndeformedPath = filePath, DeformedPath = picker.FileName };

                if (AddPair(pair))
                {
                    _lastFolder = Path.GetDirectoryName(pair.UndeformedPath) ?? _lastFolder;
                }
            }
        }

        // Manually define a pair by picking two arbitrary files (any naming convention)
        private void AddCustomPair()
        {
            string startDir = (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder)) ? _lastFolder : string.Empty;

            string undeformedPath;
            using (var picker = new OpenFileDialog
            {
                Title = "Step 1 of 2: Select the UNDEFORMED temperature file",
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                Multiselect = false,
                CheckFileExists = true,
                InitialDirectory = startDir
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                undeformedPath = picker.FileName;
            }

            string startDir2 = Path.GetDirectoryName(undeformedPath) ?? startDir;
            string deformedPath;
            using (var picker = new OpenFileDialog
            {
                Title = "Step 2 of 2: Select the DEFORMED temperature file",
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                Multiselect = false,
                CheckFileExists = true,
                InitialDirectory = (!string.IsNullOrEmpty(startDir2) && Directory.Exists(startDir2)) ? startDir2 : string.Empty
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                deformedPath = picker.FileName;
            }

            if (string.Equals(undeformedPath, deformedPath, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    this,
                    "The undeformed and deformed files cannot be the same.",
                    "Invalid pair",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var pair = new FilePair { UndeformedPath = undeformedPath, DeformedPath = deformedPath };
            if (AddPair(pair))
            {
                _lastFolder = Path.GetDirectoryName(undeformedPath) ?? _lastFolder;
            }
            else
            {
                MessageBox.Show(
                    this,
                    "This pair (or one with the same undeformed file) is already in the list.",
                    "Duplicate pair",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            UpdateSourceLabel();
        }

        private bool AddPair(FilePair pair)
        {
            // De-dupe by undeformed path
            foreach (var existing in _pairs)
            {
                if (string.Equals(existing.UndeformedPath, pair.UndeformedPath, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            _pairs.Add(pair);
            string undeformedName = Path.GetFileName(pair.UndeformedPath);
            string deformedName = Path.GetFileName(pair.DeformedPath);
            string display = "[" + pair.KindLabel + "]  " + undeformedName + "  +  " + deformedName;
            _pairList.Items.Add(new ListBoxPair(pair, display), true);
            return true;
        }

        private void ClearPairs()
        {
            _pairs.Clear();
            _pairList.Items.Clear();
            UpdateSourceLabel();
        }

        private void UpdateSourceLabel()
        {
            if (_pairs.Count == 0)
            {
                _sourceLabel.Text = "No files selected. Use 'Browse Folder...', 'Add Files...', or 'Add Custom Pair...' to begin.";
            }
            else
            {
                string folderInfo = string.IsNullOrEmpty(_lastFolder) ? string.Empty : "  (folder: " + _lastFolder + ")";
                _sourceLabel.Text = string.Format(CultureInfo.InvariantCulture,
                    "{0} pair(s) listed.{1}  Uncheck any you want to skip.",
                    _pairs.Count, folderInfo);
            }
        }

        private sealed class ListBoxPair
        {
            public FilePair Pair { get; }
            private readonly string _displayText;

            public ListBoxPair(FilePair pair, string displayText)
            {
                Pair = pair;
                _displayText = displayText;
            }

            public override string ToString() => _displayText;
        }
    }

    internal sealed class ConfirmCombineDialog : Form
    {
        private readonly NumericUpDown _col1Input;
        private readonly NumericUpDown _col2Input;

        private const int PreviewDataRows = 10;
        private const int PreviewHeaderContextRows = 2;

        public int ColumnStartFile1 => (int)_col1Input.Value;
        public int ColumnStartFile2 => (int)_col2Input.Value;

        public ConfirmCombineDialog(
            string path1, string path2,
            List<string[]> data1, List<string[]> data2,
            int lines1, int lines2,
            int lineStart1, int lineStart2,
            bool sameColumns, bool sameLines)
        {
            Text = "Confirm Data Combination";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new System.Drawing.Size(640, 620);
            Font = new System.Drawing.Font("Segoe UI", 9F);

            // Width available to wrapped content inside the layout.
            int contentWidth = ClientSize.Width - 24 /* layout padding * 2 */;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                Padding = new Padding(12),
                AutoSize = false
            };
            Controls.Add(layout);

            var preview1 = MakePreview(data1, lineStart1);
            var preview2 = MakePreview(data2, lineStart2);

            // Synchronize vertical + horizontal scrolling between the two previews.
            preview1.Scrolled += (s, e) =>
            {
                preview2.ScrollToLine(preview1.FirstVisibleLine);
                preview2.ScrollToHorizontalChar(preview1.FirstVisibleChar);
            };
            preview2.Scrolled += (s, e) =>
            {
                preview1.ScrollToLine(preview2.FirstVisibleLine);
                preview1.ScrollToHorizontalChar(preview2.FirstVisibleChar);
            };

            layout.Controls.Add(MakeLabel("File 1:", bold: true));
            layout.Controls.Add(MakePathLabel(path1, contentWidth));
            layout.Controls.Add(preview1);

            layout.Controls.Add(MakeLabel("File 2:", bold: true));
            layout.Controls.Add(MakePathLabel(path2, contentWidth));
            layout.Controls.Add(preview2);

            // Column-count warning + numeric inputs (only enabled if mismatched).
            var colGroup = new GroupBox
            {
                Text = sameColumns
                    ? "Column counts match"
                    : "Warning: files have different number of columns",
                ForeColor = sameColumns ? System.Drawing.Color.Black : System.Drawing.Color.DarkRed,
                Dock = DockStyle.Top,
                Height = 70,
                Padding = new Padding(8)
            };
            var colInner = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1
            };
            colInner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            colInner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            colInner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            colInner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            colInner.Controls.Add(new Label { Text = "0th column file 1:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            _col1Input = new NumericUpDown { Minimum = 0, Maximum = Math.Max(0, data1[lineStart1].Length - 1), Enabled = !sameColumns, Width = 70 };
            colInner.Controls.Add(_col1Input);
            colInner.Controls.Add(new Label { Text = "0th column file 2:", AutoSize = true, Margin = new Padding(16, 6, 6, 0) });
            _col2Input = new NumericUpDown { Minimum = 0, Maximum = Math.Max(0, data2[lineStart2].Length - 1), Enabled = !sameColumns, Width = 70 };
            colInner.Controls.Add(_col2Input);
            colGroup.Controls.Add(colInner);
            layout.Controls.Add(colGroup);

            // Line-count warning.
            var lineLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Top,
                Margin = new Padding(0, 8, 0, 0),
                ForeColor = sameLines ? System.Drawing.Color.Black : System.Drawing.Color.DarkRed,
                Text = sameLines
                    ? string.Format(CultureInfo.InvariantCulture, "Line counts match ({0} data rows).", lines1 - lineStart1)
                    : string.Format(CultureInfo.InvariantCulture,
                        "Warning: line counts differ. File 1: {0}, File 2: {1}. If you are sure they contain the same mesh, you can proceed.",
                        lines1, lines2)
            };
            layout.Controls.Add(lineLabel);

            // Buttons.
            var buttonPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Height = 44,
                Padding = new Padding(0, 8, 0, 0)
            };
            var continueBtn = new Button { Text = "Continue", DialogResult = DialogResult.OK, Width = 100, Height = 30 };
            var cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 100, Height = 30 };
            buttonPanel.Controls.Add(continueBtn);
            buttonPanel.Controls.Add(cancelBtn);
            Controls.Add(buttonPanel);
            AcceptButton = continueBtn;
            CancelButton = cancelBtn;
        }

        private static Label MakeLabel(string text, bool bold)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Dock = DockStyle.Top,
                Margin = new Padding(0, 4, 0, 2),
                Font = bold
                    ? new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold)
                    : new System.Drawing.Font("Segoe UI", 9F)
            };
        }

        private static Label MakePathLabel(string path, int maxWidth)
        {
            // AutoSize + MaximumSize lets the label wrap long file paths across multiple lines.
            return new Label
            {
                Text = path,
                AutoSize = true,
                Dock = DockStyle.Top,
                Margin = new Padding(0, 0, 0, 4),
                MaximumSize = new System.Drawing.Size(maxWidth, 0),
                Font = new System.Drawing.Font("Segoe UI", 9F)
            };
        }

        private static SyncedTextBox MakePreview(List<string[]> data, int firstDataRow)
        {
            // Build preview: a few rows of header context (if any) + up to PreviewDataRows of data.
            var rows = new List<string>();

            int headerStart = Math.Max(0, firstDataRow - PreviewHeaderContextRows);
            for (int i = headerStart; i < firstDataRow; i++)
            {
                rows.Add(string.Join("\t", data[i]));
            }

            int end = Math.Min(data.Count, firstDataRow + PreviewDataRows);
            for (int i = firstDataRow; i < end; i++)
            {
                rows.Add(string.Join("\t", data[i]));
            }

            return new SyncedTextBox
            {
                Text = string.Join(Environment.NewLine, rows),
                Multiline = true,
                ReadOnly = true,
                Dock = DockStyle.Top,
                Height = 150,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new System.Drawing.Font("Consolas", 9F),
                BackColor = System.Drawing.SystemColors.Window
            };
        }

        // TextBox subclass that raises a Scrolled event on scroll/mouse-wheel,
        // and exposes helpers to query / set the visible line and horizontal char offset.
        private sealed class SyncedTextBox : TextBox
        {
            private const int WM_VSCROLL = 0x0115;
            private const int WM_HSCROLL = 0x0114;
            private const int WM_MOUSEWHEEL = 0x020A;
            private const int WM_KEYDOWN = 0x0100;
            private const int EM_GETFIRSTVISIBLELINE = 0x00CE;
            private const int EM_LINESCROLL = 0x00B6;

            [DllImport("user32.dll", CharSet = CharSet.Auto)]
            private static extern int SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

            public event EventHandler? Scrolled;
            private bool _syncing;

            public int FirstVisibleLine =>
                IsHandleCreated ? SendMessage(Handle, EM_GETFIRSTVISIBLELINE, 0, 0) : 0;

            // Approximate horizontal scroll position in characters: compute from
            // first visible char index in the text (works because WordWrap is off).
            public int FirstVisibleChar
            {
                get
                {
                    if (!IsHandleCreated) return 0;
                    // GetCharIndexFromPosition for client point (0,0) returns the index
                    // of the first visible character on the topmost visible line.
                    int idx = GetCharIndexFromPosition(new System.Drawing.Point(0, 0));
                    int lineStart = GetFirstCharIndexFromLine(FirstVisibleLine);
                    return Math.Max(0, idx - lineStart);
                }
            }

            public void ScrollToLine(int targetLine)
            {
                if (!IsHandleCreated) return;
                _syncing = true;
                try
                {
                    int delta = targetLine - FirstVisibleLine;
                    if (delta != 0)
                    {
                        SendMessage(Handle, EM_LINESCROLL, 0, delta);
                    }
                }
                finally { _syncing = false; }
            }

            public void ScrollToHorizontalChar(int targetChar)
            {
                if (!IsHandleCreated) return;
                _syncing = true;
                try
                {
                    int delta = targetChar - FirstVisibleChar;
                    if (delta != 0)
                    {
                        // wParam = horizontal char delta, lParam = vertical line delta (0)
                        SendMessage(Handle, EM_LINESCROLL, delta, 0);
                    }
                }
                finally { _syncing = false; }
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (_syncing) return;

                if (m.Msg == WM_VSCROLL || m.Msg == WM_HSCROLL ||
                    m.Msg == WM_MOUSEWHEEL || m.Msg == WM_KEYDOWN)
                {
                    Scrolled?.Invoke(this, EventArgs.Empty);
                }
            }
        }
    }
}
