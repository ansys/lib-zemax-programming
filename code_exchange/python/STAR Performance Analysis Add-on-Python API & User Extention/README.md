# STAR Deformation Tool

## User Extension for Ansys Zemax OpticStudio

**Author:** Matthias Schlich  
**Date:** 16 July 2026  
**Application:** Ansys Zemax OpticStudio, STAR Module

## 1. Overview

The STAR Deformation Tool is a User Extension for Ansys Zemax OpticStudio that enables the conversion of existing Sequential STAR finite element analysis (FEA) datasets for use in Non-Sequential (NSC) STAR.

In Sequential STAR, deformation data is typically associated with individual optical surfaces. In Non-Sequential STAR, deformation data is associated with complete optical objects. Consequently, existing Sequential STAR datasets may require preprocessing before they can be imported into a Non-Sequential model.

The extension provides two independent functions:

1. **Extract volumetric deformation:** Calculates nodal displacements from pairs of undeformed and deformed temperature or stress datasets.
2. **Combine surface deformation:** Combines separate front and back surface deformation datasets into a single deformation file representing an optical object.

Both functions generate deformation files that can subsequently be imported into the Non-Sequential STAR Module.

The extension is particularly useful when converting an existing Sequential optical model into Non-Sequential mode while retaining previously generated FEA results.

### Choosing the appropriate function

| Available FEA data | Recommended function |
|---|---|
| Undeformed and deformed volumetric temperature files | Extract volumetric deformation |
| Undeformed and deformed volumetric stress files | Extract volumetric deformation |
| Separate front and back surface deformation files | Combine surface deformation |

Where suitable volumetric datasets are available, volumetric extraction is generally preferred because it preserves displacement information throughout the optical component rather than only at its surfaces. However, this does not automatically guarantee more accurate rigid-body motion (RBM) results.

**Note:** The extension is intended primarily for transmissive optical components, such as lenses, cover glasses and beam splitters.

## 2. Availability, Installation and Requirements

### 2.1 Available formats

The STAR Deformation Tool is available in two forms:

- **Compiled User Extension:** A ready-to-use Windows executable, `STARExtractVolumetricDeformation.exe`, for installation and launch from OpticStudio. This is the recommended option for users who only need to run the tool.
- **C# source code:** The open-source C# project, including `Program.cs`, the Visual Studio solution and project files, for users who wish to inspect, modify or build the extension themselves.

Both forms implement the same two conversion workflows described below. The source project targets **.NET Framework 4.6.2** and references the OpticStudio ZOS-API libraries.

### 2.2 Requirements

- Ansys Zemax OpticStudio with a valid licence supporting the ZOS-API.
- Windows.
- The compiled extension or a locally built executable.
- Compatible FEA datasets exported as text files.

The project target framework is not a guarantee of compatibility with every OpticStudio release.

### 2.3 Install and launch the compiled extension

1. Download the compiled executable.
2. Copy `STARExtractVolumetricDeformation.exe` into the OpticStudio User Extensions directory appropriate to the installed version.
3. Start OpticStudio.
4. Open the User Extensions interface and launch the extension.
5. In the **STAR Deformation Tool** dialog, choose one of the two conversion functions and click **Continue**.

The extension must be launched from OpticStudio: it connects to the running application through the ZOS-API in plug-in mode.

### 2.4 Build from C# source (optional)

1. Download the C# source project.
2. Open `CSharpUserExtensionApplication.sln` in a compatible Visual Studio installation.
3. Ensure that the OpticStudio ZOS-API libraries and `ZOSAPI_NetHelper.dll` are available at the paths expected by the project. If necessary, adjust the project references or the `ZemaxRoot` build property.
4. Build the project in **Release** configuration.
5. Locate the resulting `STARExtractVolumetricDeformation.exe` under the project's `bin/Release` directory.
6. Install and launch the executable as described in Section 2.3.

## 3. General Workflow

**Step 1: Prepare the input datasets.** Ensure that the required FEA files are available and correspond to the same optical component and load case.

**Step 2: Launch the extension.** Open the STAR Deformation Tool from OpticStudio.

**Step 3: Select the operation.** The initial dialog offers:

- `Extract volumetric deformation (from Temperature or Stress file pairs)`
- `Combine surface deformation files into a single output (front + back surfaces)`

Choose the required function and click **Continue**.

**Step 4: Select the input files.** Use automatic detection or manual selection as appropriate.

**Step 5: Review and process.** Confirm that the selected files represent the intended optical component before generating output.

**Step 6: Import the resulting dataset.** Load the deformation file into the corresponding NSC object through the STAR Module.

**Step 7: Validate.** Inspect the imported data using the Multiphysics Data Viewer and compare the deformation with the original FEA results.

## 4. Option 1: Extract Volumetric Deformation

### 4.1 Purpose

This function reconstructs volumetric deformation data from two corresponding FEA datasets representing the undeformed and deformed configurations of an optical component.

The input files may contain temperature or stress data. The extension **does not calculate deformation from temperature or stress values**. Instead, it uses the nodal coordinates stored in the two datasets to calculate each displacement:

```text
u_i = x_i,deformed - x_i,undeformed
```

The output contains the original nodal coordinates and corresponding displacement vectors.

### 4.2 Prepare the input files

For each component, provide:

1. **Undeformed dataset:** Original nodal coordinates.
2. **Deformed dataset:** Coordinates of the same nodes after the FEA load case.

Both files must represent the same component and field, contain corresponding nodes **in the same row order**, and use consistent units and coordinate systems. The extension does not match nodes by ID.

Recommended filenames for automatic detection:

**Temperature:**

```text
Surface_01_Temperature.txt
Surface_01_Temperature_deformed.txt
```

**Stress:**

```text
Surface_01_Stress.txt
Surface_01_Stress_deformed.txt
```

The tool searches for a counterpart with the `_deformed` suffix. When both stress and temperature pairs exist for the same base filename, automatic detection prioritises the stress pair.

### 4.3 Run the extraction

1. Launch the extension and select **Extract volumetric deformation (from Temperature or Stress file pairs)**, then click **Continue**.
2. In the file-selection window, choose one of the following:

   | Control | Use |
   |---|---|
   | **Browse Folder...** | Detect matching pairs automatically in a folder. |
   | **Add Files...** | Select individual files and attempt counterpart detection. |
   | **Add Custom Pair...** | Select undeformed and deformed files explicitly. |

3. Review the listed pairs. Uncheck any that should not be processed, then click **Process Selected**. Multiple pairs may be processed in one run.
4. For each pair, review the side-by-side file previews and row/column warnings in the confirmation dialog. Adjust the starting column if needed, and click **Continue** only when the files correspond correctly.
5. Review the proposed output filename. Optionally replace a Sequential `Surface_XX` token with the relevant NSC `Object_YY` number, or retain the original name.
6. Confirm to write the output. A completion message reports the number of files exported.

**Important:** The extension checks that the temperature value (one column) or stress values (six columns) match across corresponding rows. A mismatch causes that pair to be skipped. Equal row counts alone do not prove correct node correspondence.

### 4.4 Output

Example:

```text
Surface_01_Temperature.txt
    -> Surface_01_Volumetric_Deformation.txt
    -> optionally Object_03_Volumetric_Deformation.txt
```

The output is a tab-separated text file containing:

```text
X    Y    Z    dX    dY    dZ
```

- `X, Y, Z`: Original nodal coordinates.
- `dX, dY, dZ`: Calculated displacement components.

Comment lines identify the two source files used for the conversion.

## 5. Option 2: Combine Surface Deformation Files

### 5.1 Purpose

This function combines existing Sequential STAR front and back surface deformation datasets into a single deformation file for an NSC object. It **concatenates** the selected surface nodal data; it does not interpolate deformation throughout the optical component.

### 5.2 Prepare the input files

For example:

```text
Surface_01_Deformation.txt
Surface_02_Deformation.txt
```

The files must represent surfaces of the same component and load case, with consistent units, coordinate systems and displacement columns.

The expected columns are:

```text
X    Y    Z    dX    dY    dZ
```

An optional seventh `Weight` column is supported.

### 5.3 Run the combination

1. Launch the extension and select **Combine surface deformation files into a single output (front + back surfaces)**, then click **Continue**.
2. Select the input files using the combination window:

   | Control | Use |
   |---|---|
   | **Browse Folder...** | Automatically detect and group surface deformation files. |
   | **Add Files...** | Add individual files to a group. |
   | **New Group** | Create a group for an optical component. |
   | **Move to Group...** | Correct an automatic grouping. |
   | **Remove** | Remove a file or group. |
   | **Rename Group** | Change the proposed output filename stem. |

3. **Review the groups carefully.** Automatic grouping uses surface numbering and the presence of associated temperature or stress files to infer front and back surfaces. Correct any inappropriate grouping manually.
4. Ensure that each group to be combined contains at least two surface deformation files for one optical component. Single-file groups are skipped.
5. Click **Combine**.
6. Optionally rename the output by mapping `Surface_XX` to `Object_YY` in the output filename dialog, then confirm the file write.
7. Review the generated file and the completion message.

### 5.4 Output

Example:

```text
Surface_01_Deformation.txt + Surface_02_Deformation.txt
    -> Surface_01_Combined_Deformation.txt
    -> optionally Object_03_Combined_Deformation.txt
```

The combined file contains the concatenated data rows:

```text
X    Y    Z    dX    dY    dZ
```

If **all** source files have a seventh weighting column, the output retains `Weight`. Otherwise, the weight column is omitted. The file header lists the contributing source files.

## 6. Import into Non-Sequential STAR and Validate

After either conversion:

1. Open the corresponding Non-Sequential optical model in OpticStudio.
2. Identify the NSC object that represents the converted optical component.
3. Import the generated deformation file using the STAR Module.
4. Confirm the correct object association, coordinate frame, orientation and units.
5. Inspect the deformation field in the Multiphysics Data Viewer.
6. Compare the displacement magnitudes and directions with the original FEA results.
7. Evaluate the optical system with and without the deformation applied. Where possible, compare against the original Sequential STAR analysis.

Recommended checks:

- Correct number of nodes and expected surfaces.
- Consistent FEA and OpticStudio coordinate systems.
- Physically reasonable displacement directions and magnitudes.
- Correct NSC object assignment.
- Optical response consistent with the applied mechanical or thermal load.

## 7. Important Considerations and Limitations

### Volumetric versus surface deformation

Volumetric datasets provide displacement information throughout the optical component, whereas combined surface datasets contain the information available on the original optical surfaces. More complete data does not by itself guarantee more accurate RBM results; accuracy also depends on the FEA mesh, data quality and RBM determination method.

### Node correspondence

For volumetric extraction, corresponding nodes must appear in the **same order** in the undeformed and deformed files. The extension subtracts coordinates row by row rather than performing a geometric node-matching search.

### Coordinate systems and units

The extension does not automatically correct inconsistent units or reference frames. Verify the relationship between the FEA coordinate system and the NSC object before using the results.

### Scope

The tool converts existing FEA datasets; it does not perform a new mechanical or thermal simulation. It is intended primarily for transmissive optical elements. Other object types require separate suitability checks.

## 8. Troubleshooting

| Problem | Possible cause | Recommended action |
|---|---|---|
| No file pairs detected | Unexpected filename pattern | Use **Add Files...** or **Add Custom Pair...**. |
| Temperature or stress mismatch | Different field values or node ordering | Verify the FEA exports, matching field values and row order. |
| Different row counts | Different mesh or export structure | Check node correspondence before proceeding. |
| Incorrect output filename | Sequential surface numbering differs from NSC object numbering | Use optional object-number renaming. |
| Unexpected displacement magnitudes | Unit, coordinate or node-order mismatch | Compare source coordinates and calculated displacements. |
| Incorrect surface grouping | Automatic front/back detection was unsuitable | Reassign files manually before combining. |
| No combined output | Group contains only one file | Provide at least two surface files in the group. |
| Weighting information missing | One or more input files lack `Weight` | Verify input column consistency. |
| Extension fails to start | OpticStudio connection or API licence issue | Launch from OpticStudio and check the installation and licence. |

## 9. Summary

The STAR Deformation Tool supports the reuse of Sequential STAR FEA results in Non-Sequential STAR through two workflows:

- **Extract volumetric deformation:** Derive nodal displacements from undeformed/deformed temperature or stress file pairs.
- **Combine surface deformation:** Concatenate front and back surface deformation data into one object-level file.

The tool is distributed as both a **compiled User Extension** for immediate use and **open-source C# code** for inspection, modification and rebuilding. Both workflows require validation of the converted deformation data before it is used in optical performance analysis.
