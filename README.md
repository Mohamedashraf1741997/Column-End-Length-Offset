# EzFlow Column End Offset for ETABS 21

[اقرأ التعليمات بالعربي](README.ar.md)

An ETABS plugin that sets the **End Length Offset** and the **Effective Length Factors (K Major / K Minor)** of every concrete column in the model, based on the beams and slabs at the top of each column. You check every value before anything is written, and you can undo the last run.

![EzFlow Column End Offset window](docs/screenshot.png)

## What you need
- Windows and **ETABS 21** (tested on 21.2.0). Other versions, including ETABS 22, are not supported by the installer.
- Concrete frame design code **ACI 318-08, 318-14 or 318-19**.
- No administrator rights.

## Install
1. Download `EzFlowEtabs-v1.0.zip` from **Releases** on this page.
2. Right-click the file, choose **Extract All**, and open the extracted folder. Do not run the installer from inside the zip.
3. **Close ETABS.**
4. Double-click `Install.bat`. If Windows shows "Windows protected your PC", choose **More info**, then **Run anyway**.
5. When you see the green "Installed" line, open ETABS 21. The plugin is in **Tools › EzFlow Column End Offset**.

ETABS may show a *Plugin Warning* when you start the plugin. This is its standard message for third-party plugins; choose **Yes** to continue.

To update, close ETABS and run the new `Install.bat`.

## Use
1. **Save a copy of your model.**
2. Open the model and set the concrete frame design code.
3. To work on some columns only, select them in ETABS first.
4. Open **Tools › EzFlow Column End Offset**.
5. Choose the entire project or the selected columns, and a story if needed.
6. Check the table. **NOW IN ETABS** shows the current values; the columns before it show the new ones. Untick any column you do not want to change.
7. Open the **Review** filter and read the notes. These columns are not ticked until you tick them yourself. A column with no beam or slab at its top cannot be ticked.
8. Click **Apply**, save the model, then run the analysis and design again.

**Locked model:** the plugin asks before unlocking it. Unlocking deletes the analysis and design results.

**Undo last run** puts back the previous offsets and K factors. It does not bring back deleted results. Keep the model at the same path and file name, because the undo is found by them.

## How the values are calculated

H is the full column length. *Major* means the beam runs along the column's local axis 2, so it bends the column about its major axis.

| Case | At the top of the column | End Length Offset | K factors |
|---|---|---|---|
| 1 | Slab both ways | End-I = 0, End-J = slab thickness | Program determined |
| 2 | Beam one way, slab the other | End-I = End-J = 0 | (H − depth) ÷ H in each direction |
| 3 | Beams of different depth | End-I = End-J = 0 | (H − depth) ÷ H in each direction |
| 4 | Beams of equal depth | Automatic from Connectivity | Program determined |

**Example (case 3):** H = 4000 mm, a 700 mm beam in the major direction and a 600 mm beam in the minor direction.
K Major = (4000 − 700) ÷ 4000 = 0.825 and K Minor = (4000 − 600) ÷ 4000 = 0.850.

**Why K?** The automatic offset in ETABS deducts the deepest beam in both directions. When the two depths differ, the K factors give each direction its own clear length.

Details:
- If several beams or slabs meet in one direction, the deepest is used and a note is shown. This includes drop panels.
- A beam no deeper than the slab counts as slab. Beams under 100 mm deep are treated as dummy sections and ignored.
- The rigid-zone factor applies to case 1 only. The default is 0, and you can change it in the window.
- Old K overwrites are replaced. Unbraced length ratio overwrites go back to program determined in all cases.
- Only columns assigned to concrete frame design are included.

**A column is marked Review when:**
- there is no beam or slab at its top;
- there is a beam one way and no slab;
- a beam is skewed more than 30° from the column axes;
- a beam is upstand or offset vertically;
- a beam or slab meets the column between its ends;
- a beam depth or slab thickness could not be read;
- the beam or slab is deeper than the column height.

## Engineering note
These rules follow a common design-office approach and are not a code requirement. They represent clear length only: the K factors do not account for sway or for the stiffness of the joints. Check that the method suits your project and code. The design engineer is responsible for the final values. The software is provided as is, without warranty.

## Problems

| Problem | What to do |
|---|---|
| The plugin is not in the Tools menu | Close ETABS, run `Install.bat` again, then open ETABS **21** |
| "Close ETABS first" | Close every ETABS window. If it still appears, end ETABS in Task Manager |
| "EzFlowEtabs.dll not found" | Extract the whole zip before running `Install.bat` |
| **Apply** is disabled | Read the message at the bottom of the window. Usually the design code is not supported or no column is ticked |
| Some columns are missing | They are not assigned to concrete frame design |

For anything else, open an **Issue** with your ETABS version, the design code, and a screenshot. Do not upload confidential models.

## Uninstall
Close ETABS, open PowerShell in the extracted folder and run:
```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
```

## Build from source
You need the .NET SDK and ETABS 21 in its default folder.
```powershell
.\build.ps1             # creates dist\EzFlowEtabs.dll
.\build.ps1 -Test       # also opens a separate ETABS and checks every case
.\install.ps1           # installs the build; close ETABS first
```

| File | Purpose |
|---|---|
| `src/Engine.cs` | Geometry and calculation rules |
| `src/EtabsModel.cs` | Reads from and writes to ETABS, and keeps the undo data |
| `src/MainWindow.xaml` | Window |
| `tests/` | Checks on a model built by the test itself |
