import clr, os, winreg
from itertools import islice
import numpy as np
from matplotlib import pyplot as plt
import clr


# This boilerplate requires the 'pythonnet' module.
# The following instructions are for installing the 'pythonnet' module via pip:
#    1. Ensure you are running a Python version compatible with PythonNET. Check the article "ZOS-API using Python.NET" or
#    "Getting started with Python" in our knowledge base for more details.
#    2. Install 'pythonnet' from pip via a command prompt (type 'cmd' from the start menu or press Windows + R and type 'cmd' then enter)
#
#        python -m pip install pythonnet

class PythonStandaloneApplication(object):
    class LicenseException(Exception):
        pass

    class ConnectionException(Exception):
        pass

    class InitializationException(Exception):
        pass

    class SystemNotPresentException(Exception):
        pass

    def __init__(self, path=None):
        # determine location of ZOSAPI_NetHelper.dll & add as reference
        aKey = winreg.OpenKey(winreg.ConnectRegistry(None, winreg.HKEY_CURRENT_USER), r"Software\Zemax", 0,
                              winreg.KEY_READ)
        zemaxData = winreg.QueryValueEx(aKey, 'ZemaxRoot')
        NetHelper = os.path.join(os.sep, zemaxData[0], r'ZOS-API\Libraries\ZOSAPI_NetHelper.dll')
        winreg.CloseKey(aKey)
        clr.AddReference(NetHelper)
        import ZOSAPI_NetHelper

        # Find the installed version of OpticStudio
        # if len(path) == 0:
        if path is None:
            isInitialized = ZOSAPI_NetHelper.ZOSAPI_Initializer.Initialize()
        else:
            # Note -- uncomment the following line to use a custom initialization path
            isInitialized = ZOSAPI_NetHelper.ZOSAPI_Initializer.Initialize(path)

        # determine the ZOS root directory
        if isInitialized:
            dir = ZOSAPI_NetHelper.ZOSAPI_Initializer.GetZemaxDirectory()
        else:
            raise PythonStandaloneApplication.InitializationException(
                "Unable to locate Zemax OpticStudio.  Try using a hard-coded path.")

        # add ZOS-API referencecs
        clr.AddReference(os.path.join(os.sep, dir, "ZOSAPI.dll"))
        clr.AddReference(os.path.join(os.sep, dir, "ZOSAPI_Interfaces.dll"))
        import ZOSAPI

        # create a reference to the API namespace
        self.ZOSAPI = ZOSAPI

        # create a reference to the API namespace
        self.ZOSAPI = ZOSAPI

        # Create the initial connection class
        self.TheConnection = ZOSAPI.ZOSAPI_Connection()

        if self.TheConnection is None:
            raise PythonStandaloneApplication.ConnectionException("Unable to initialize .NET connection to ZOSAPI")

        self.TheApplication = self.TheConnection.CreateNewApplication()
        if self.TheApplication is None:
            raise PythonStandaloneApplication.InitializationException("Unable to acquire ZOSAPI application")

        if self.TheApplication.IsValidLicenseForAPI == False:
            raise PythonStandaloneApplication.LicenseException("License is not valid for ZOSAPI use")

        self.TheSystem = self.TheApplication.PrimarySystem
        if self.TheSystem is None:
            raise PythonStandaloneApplication.SystemNotPresentException("Unable to acquire Primary system")

    def __del__(self):
        if self.TheApplication is not None:
            self.TheApplication.CloseApplication()
            self.TheApplication = None

        self.TheConnection = None

    def OpenFile(self, filepath, saveIfNeeded):
        if self.TheSystem is None:
            raise PythonStandaloneApplication.SystemNotPresentException("Unable to acquire Primary system")
        self.TheSystem.LoadFile(filepath, saveIfNeeded)

    def CloseFile(self, save):
        if self.TheSystem is None:
            raise PythonStandaloneApplication.SystemNotPresentException("Unable to acquire Primary system")
        self.TheSystem.Close(save)

    def SamplesDir(self):
        if self.TheApplication is None:
            raise PythonStandaloneApplication.InitializationException("Unable to acquire ZOSAPI application")

        return self.TheApplication.SamplesDir

    def ExampleConstants(self):
        if self.TheApplication.LicenseStatus == self.ZOSAPI.LicenseStatusType.PremiumEdition:
            return "Premium"
        elif self.TheApplication.LicenseStatus == self.ZOSAPI.LicenseStatusType.EnterpriseEdition:
            return "Enterprise"
        elif self.TheApplication.LicenseStatus == self.ZOSAPI.LicenseStatusType.ProfessionalEdition:
            return "Professional"
        elif self.TheApplication.LicenseStatus == self.ZOSAPI.LicenseStatusType.StandardEdition:
            return "Standard"
        elif self.TheApplication.LicenseStatus == self.ZOSAPI.LicenseStatusType.OpticStudioHPCEdition:
            return "HPC"
        else:
            return "Invalid"

    def reshape(self, data, x, y, transpose=False):
        """Converts a System.Double[,] to a 2D list for plotting or post processing

        Parameters
        ----------
        data      : System.Double[,] data directly from ZOS-API
        x         : x width of new 2D list [use var.GetLength(0) for dimension]
        y         : y width of new 2D list [use var.GetLength(1) for dimension]
        transpose : transposes data; needed for some multi-dimensional line series data

        Returns
        -------
        res       : 2D list; can be directly used with Matplotlib or converted to
                    a numpy array using numpy.asarray(res)
        """
        if type(data) is not list:
            data = list(data)
        var_lst = [y] * x;
        it = iter(data)
        res = [list(islice(it, i)) for i in var_lst]
        if transpose:
            return self.transpose(res);
        return res

    def transpose(self, data):
        """Transposes a 2D list (Python3.x or greater).

        Useful for converting mutli-dimensional line series (i.e. FFT PSF)

        Parameters
        ----------
        data      : Python native list (if using System.Data[,] object reshape first)

        Returns
        -------
        res       : transposed 2D list
        """
        if type(data) is not list:
            data = list(data)
        return list(map(list, zip(*data)))


if __name__ == '__main__':
    zos = PythonStandaloneApplication()

    # load local variables
    ZOSAPI = zos.ZOSAPI
    TheApplication = zos.TheApplication
    TheSystem = zos.TheSystem

    # creates a new API directory
    if not os.path.exists(TheApplication.SamplesDir + "\\API\\Python"):
        os.makedirs(TheApplication.SamplesDir + "\\API\\Python")

    sampleDir = TheApplication.SamplesDir

    # Make new file
    testFile = os.path.join(os.sep, sampleDir, r'API\Python\CPO_workflow.zmx')
    TheSystem.New(False)
    TheSystem.SaveAs(testFile)

    TheSystem.SystemData.MaterialCatalogs.AddCatalog('TMP0229')

    TheSystemData = TheSystem.SystemData
    TheSystemData.Aperture.ApertureType = ZOSAPI.SystemData.ZemaxApertureType.ObjectSpaceNA
    TheSystemData.Aperture.ApertureValue = 0.1
    TheSystemData.Aperture.ApodizationType = ZOSAPI.SystemData.ZemaxApodizationType.Uniform

    gcrs = TheSystemData.Aperture.GCRS
    gcrs.SetSelectedSurface(2)

    # Fields
    field1 = TheSystemData.Fields.GetField(1)
    field1.X = 4.359

    # # Access system wavelengths
    wavelengths = TheSystem.SystemData.Wavelengths

    # # Set wavelength 1 to 1.550 micrometers
    wavelengths.GetWavelength(1).Wavelength = 1.550

    # Lens data
    TheLDE = TheSystem.LDE
    TheLDE.InsertNewSurfaceAt(1)
    TheLDE.InsertNewSurfaceAt(2)
    TheLDE.InsertNewSurfaceAt(3)
    TheLDE.InsertNewSurfaceAt(4)
    TheLDE.InsertNewSurfaceAt(5)
    TheLDE.InsertNewSurfaceAt(6)
    TheLDE.InsertNewSurfaceAt(7)

    Surface_0 = TheLDE.GetSurfaceAt(0)
    Surface_1 = TheLDE.GetSurfaceAt(1)
    Surface_2 = TheLDE.GetSurfaceAt(2)
    Surface_3 = TheLDE.GetSurfaceAt(3)
    Surface_4 = TheLDE.GetSurfaceAt(4)
    Surface_5 = TheLDE.GetSurfaceAt(5)
    Surface_6 = TheLDE.GetSurfaceAt(6)
    Surface_7 = TheLDE.GetSurfaceAt(7)
    Surface_8 = TheLDE.GetSurfaceAt(8)
    Surface_9 = TheLDE.GetSurfaceAt(9)

    # Changes surface cells in LDE
    Surface_0.Material = 'N348'
    Surface_0.SemiDiameter = 0.057
    Surface_0.Thickness = 0

    Surface_1.Thickness = 0
    Surface_1.Comment = 'POP Start'
    Surface_1.Material = 'N348'
    Surface_1.SemiDiameter = 0.2

    drawData = Surface_1.DrawData  # Access Draw Data

    drawData.DrawLocalAxis = True  # Enable Local Axis display


    Surface_2.Thickness = 0.75
    # Surface_2.Comment = 'front of lens'
    Surface_2.Material = 'N348'
    Surface_2.SemiDiameter = 0.200

    Surface_3.Thickness = 0
    # Surface_3.Comment = 'rear of lens'
    Surface_3.Material = 'N348'
    Surface_3.SemiDiameter = 0.200

    Surface_4.Thickness = 0
    Surface_4.Radius = -.500
    Surface_4.Coating = 'AR'
    Surface_4.SemiDiameter = 0.200
    radiusCell = Surface_4.GetCellAt(int(ZOSAPI.Editors.LDE.SurfaceColumn.Radius))
    radiusCell.MakeSolveVariable()
    thicknessCell = Surface_4.GetCellAt(int(ZOSAPI.Editors.LDE.SurfaceColumn.Thickness))
    thicknessCell.MakeSolveVariable()

    Surface_5.Thickness = 0.3
    Surface_5.SemiDiameter = 0.200
    Surface_5.IsStop = True
    # thicknessCell= Surface_5.GetCellAt(int(ZOSAPI.Editors.LDE.SurfaceColumn.Thickness))
    # thicknessCell.MakeSolveVariable()

    Surface_6.Comment = 'lateral shift to chief ray'
    Surface_7.Comment = 'decenter mode'
    Surface_8.Comment = 'tilt abt y to chief ray'
    CB = Surface_6.GetSurfaceTypeSettings(ZOSAPI.Editors.LDE.SurfaceType.CoordinateBreak)
    Surface_6.ChangeType(CB)
    Surface_7.ChangeType(CB)
    Surface_8.ChangeType(CB)

    Surface_6 = TheLDE.GetSurfaceAt(6)
    ParameterPickup = Surface_6.GetCellAt(12).CreateSolveType(ZOSAPI.Editors.SolveType.PickupChiefRay)
    ParameterPickup._S_PickupChiefRay.Field = 1
    Surface_6.GetCellAt(12).SetSolveData(ParameterPickup)

    Surface_8 = TheLDE.GetSurfaceAt(8)
    ParameterPickup = Surface_8.GetCellAt(15).CreateSolveType(ZOSAPI.Editors.SolveType.PickupChiefRay)
    ParameterPickup._S_PickupChiefRay.Field = 1
    Surface_8.GetCellAt(15).SetSolveData(ParameterPickup)

    Surface_9.SemiDiameter = 0.200

    # Merit Function Editor Operands and Optimization

    mfe = TheSystem.MFE

    op = mfe.AddOperand()
    op.ChangeType(ZOSAPI.Editors.MFE.MeritOperandType.POPD)

    op.GetCellAt(2).IntegerValue = 9  # Surface
    op.GetCellAt(3).IntegerValue = 1  # Wave
    op.GetCellAt(4).IntegerValue = 1  # Field

    # Example target
    op.Target = 0.0
    op.Weight = 1.0

    mfe.CalculateMeritFunction()

    LocalOpt = TheSystem.Tools.OpenLocalOptimization()
    LocalOpt.Algorithm = (
     ZOSAPI.Tools.Optimization.OptimizationAlgorithm.DampedLeastSquares
    )

    LocalOpt.NumberOfCores = 8
    LocalOpt.NumberToSave = (
    ZOSAPI.Tools.Optimization.OptimizationSaveCount.Save_10
    )

    initialMF = mfe.CalculateMeritFunction()
    print("Initial Merit Function =", initialMF)

    #LocalOpt.RunAndWaitForCompletion()

    #finalMF = mfe.CalculateMeritFunction()
    #print("Final Merit Function =", finalMF)

    LocalOpt.Close()

    # ----------------------------------------------------------------------
    # POP and BFV Analysis
    # ----------------------------------------------------------------------
    # Create POP analysis
    pop = TheSystem.Analyses.New_Analysis(ZOSAPI.Analysis.AnalysisIDM.PhysicalOpticsPropagation)

    # Get settings
    settings = pop.GetSettings().__implementation__

    settings.BeamType = ZOSAPI.Analysis.PhysicalOptics.POPBeamTypes.File
    settings.BeamTypeFilename = "Microlens__OUT.zbf"
    # settings.BeamTypeFilename = "GC_generic_Si-top__out_24-06-10_03.zbf"
    # Source Beam file path C:\Users\Username\Documents\Zemax\POP\BEAMFILES
    # Load saved Configuration file for POP Analysis
    # settings.LoadFrom(r"C:\Users\Username\Documents\Zemax\Autosave\Recovered\Microlens__OUT.CFG")

    pop.ApplyAndWaitForCompletion()

    # Create BeamFile Viewer Analysis
    BFV = TheSystem.Analyses.New_Analysis(ZOSAPI.Analysis.AnalysisIDM.BeamFileViewer)

    settings = BFV.GetSettings()

    # Load saved Configuration file for BeamFile Viewer
    settings.LoadFrom(r"C:\Users\prasathr\Documents\Zemax\Autosave\Recovered\BFV.CFG")

    # BFV.ApplyAndWaitForCompletion()

    # ----------------------------------------------------------------------
    # Tolerance Analysis
    # ----------------------------------------------------------------------

    tde = TheSystem.TDE

    # Clear old operands if desired
    tde.DeleteAllRows()

    # ----------------------------------------------------------------------
    # Tolerance Wizard Setup
    # ----------------------------------------------------------------------
    # wiz = tde.SEQToleranceWizard

    # Surface tolerances
    # wiz.SurfaceRadius = 0.05
    # wiz.SurfaceThickness = 0.02

    # wiz.SurfaceDecenterX = 0.01
    # wiz.SurfaceDecenterY = 0.01

    # wiz.SurfaceTiltX = 0.05
    # wiz.SurfaceTiltY = 0.05

    # Element tolerances
    # wiz.ElementDecenterX = 0.01
    # wiz.ElementDecenterY = 0.01

    # wiz.ElementTiltXDegrees = 0.05
    # wiz.ElementTiltYDegrees = 0.05

    # Disable unused tolerances
    # wiz.IsIndexUsed = False
    # wiz.IsIndexAbbePercentageUsed = False
    # wiz.IsSurfaceSandAIrregularityUsed = False

    # Populate TDE
    # wiz.OK()

    # print("Tolerance operands created")
    # print("Number of operands:", tde.NumberOfOperands)

    # Radius tolerance on Surface 4
    # op = tde.AddOperand()
    # op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TRAD)
    # op.GetCellAt(2).IntegerValue = 4
    # op.GetCellAt(4).DoubleValue = 0.05
    # op.GetCellAt(6).DoubleValue = -0.1
    # op.GetCellAt(7).DoubleValue = 0.1

    # Thickness tolerance on Surface 2
    # op = tde.AddOperand()
    # op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TTHI)
    # op.GetCellAt(2).IntegerValue = 2
    # op.GetCellAt(6).DoubleValue = -0.001
    # op.GetCellAt(7).DoubleValue = 0.001

    # Thickness tolerance on Surface 5
    # op = tde.AddOperand()
    # op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TTHI)
    # op.GetCellAt(2).IntegerValue = 5
    # op.GetCellAt(6).DoubleValue = -0.001
    # op.GetCellAt(7).DoubleValue = 0.001

    # Decenter X on Coordinate Break 6
    # op = tde.AddOperand()
    # op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TEDX)
    # op.GetCellAt(2).IntegerValue = 6
    # op.GetCellAt(6).DoubleValue = -0.001
    # op.GetCellAt(7).DoubleValue = 0.001

    # Decenter Y on Coordinate Break 6
    # op = tde.AddOperand()
    # op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TEDY)
    # op.GetCellAt(1).IntegerValue = 6
    # op.GetCellAt(2).DoubleValue = 0.01

    # Tilt X on Coordinate Break 8
    # op = tde.AddOperand()
    # op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TETX)
    # op.GetCellAt(1).IntegerValue = 8
    # op.GetCellAt(2).DoubleValue = 0.05

    # Tilt Y on Coordinate Break 8
    # op = tde.AddOperand()
    # op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TETY)
    # op.GetCellAt(2).IntegerValue = 8
    # op.GetCellAt(6).DoubleValue = -0.001
    # op.GetCellAt(7).DoubleValue = 0.001

    # Refractive Index
    # op = tde.AddOperand()
    # op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TIND)
    # op.GetCellAt(2).IntegerValue = 2
    # op.GetCellAt(6).DoubleValue = -0.001
    # op.GetCellAt(7).DoubleValue = 0.001
    # Surface_6.GetCellAt(12).MakeSolveFixed()

    # --------------------------------------------------
    # Tolerance Data Editor
    # --------------------------------------------------

    op = tde.AddOperand()
    op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TPAR)

    radiusCell = Surface_4.GetCellAt(
        int(ZOSAPI.Editors.LDE.SurfaceColumn.Radius)
    )
    radiusCell.MakeSolveFixed()

    Surface_6.GetCellAt(12).MakeSolveFixed()
    Surface_8.GetCellAt(15).MakeSolveFixed()
    TheSystem.Tools.RemoveAllVariables()

    # Surface
    op.GetCellAt(2).IntegerValue = 8

    # Parameter 4 = Tilt Y
    op.GetCellAt(3).IntegerValue = 4

    # Tolerance Limits
    op.GetCellAt(6).DoubleValue = 15
    op.GetCellAt(7).DoubleValue = 17

    op = tde.AddOperand()
    op.ChangeType(ZOSAPI.Editors.TDE.ToleranceOperandType.TPAR)
    op.GetCellAt(2).IntegerValue = 6

    # Parameter 4 = Tilt Y
    op.GetCellAt(3).IntegerValue = 1

    # Tolerance Limits
    op.GetCellAt(6).DoubleValue = 0.05
    op.GetCellAt(7).DoubleValue = 0.1
    # ----------------------------------------------------------------------
    # Save tolerance editor setup
    # ----------------------------------------------------------------------

    tol_file = r"C:\Temp\ToleranceData.TOL"

    try:
        tde.SaveToleranceFile(tol_file)
        print("Tolerance file saved:", tol_file)
    except:
        pass

    # ----------------------------------------------------------------------
    # Open Tolerancing Tool
    # ----------------------------------------------------------------------

    tol = TheSystem.Tools.OpenTolerancing()

    # Criterion
    tol.Criterion = (
        ZOSAPI.Tools.Tolerancing.Criterions.MeritFunction
    )

    # Monte Carlo settings
    tol.NumberOfRuns = 100
    # tol.NumberToSave = 20

    # Sensitivity analysis
    tol.RunSensitivity = True
    tol.SaveTolDataFile = True

    # Specify ZTD filename
    tol.TolDataFile = "ToleranceResults.ZTD"

    print("Starting tolerancing...")


    tol.RunAndWaitForCompletion()

    # --------------------------------------------------
    # Histogram and Yield Analysis
    # --------------------------------------------------

    def extract_series(results):

        extracted = []

        for i in range(results.NumberOfDataSeries):

            series = results.DataSeries[i]

            xData = series.XData.Data
            yData = series.YData.Data

            for k in range(series.NumSeries):

                x = []
                y = []

                for j in range(xData.Length):
                    x.append(float(xData[j]))
                    y.append(float(yData[j, k]))

                extracted.append((x, y))

        return extracted


    # --------------------------------------------------
    # Histogram Analysis
    # --------------------------------------------------

    hist = TheSystem.Analyses.New_TolerancingHistogram()

    hist_settings = hist.GetSettings()
    hist_settings = hist.GetSettings().__implementation__
    hist_settings.Filename = "ToleranceResults.ZTD"
    hist_settings.MinValue = 0.0
    hist_settings.MaxValue = 0.0
    hist.ApplyAndWaitForCompletion()

    hist_results = hist.GetResults()

    hist_data = extract_series(hist_results)

    print("Histogram data retrieved")

    # plt.figure(figsize=(9, 5))
    #
    # for x, y in hist_data:
    #
    #     if len(x) > 1:
    #         width = abs(x[1] - x[0]) * 0.9
    #         plt.bar(x, y, width=width, alpha=0.7)
    #
    # plt.xlabel("Tolerance Criterion Value")
    # plt.ylabel("Frequency")
    # plt.title("OpticStudio Tolerance Histogram")
    # plt.grid(True)
    # plt.tight_layout()
    # plt.show()
    hist.Close()

    # --------------------------------------------------
    # Yield Analysis
    # --------------------------------------------------

    yield_analysis = TheSystem.Analyses.New_TolerancingYield()

    yield_settings = yield_analysis.GetSettings()
    yield_settings.Filename = "ToleranceResults.ZTD"

    yield_analysis.ApplyAndWaitForCompletion()

    yield_results = yield_analysis.GetResults()

    yield_data = extract_series(yield_results)

    print("Yield data retrieved")

    # plt.figure(figsize=(9, 5))
    #
    # for x, y in yield_data:
    #
    #     plt.plot(x, y, linewidth=2)
    #
    # plt.xlabel("Tolerance Criterion Value")
    # plt.ylabel("Cumulative Yield (%)")
    # plt.title("OpticStudio Tolerance Yield")
    # plt.grid(True)
    # plt.tight_layout()
    # plt.show()

    yield_analysis.Close()

    print("Histogram and Yield analyses completed")

    surf8 = TheLDE.GetSurfaceAt(6)

    tilt_values = np.linspace(0.07,0.1,50)

    mf_values = []

    for tilt in tilt_values:

        surf8.GetCellAt(12).DoubleValue = float(tilt)
        pop.ApplyAndWaitForCompletion()
        mf = mfe.CalculateMeritFunction()
        mf_values.append(mf)

    # Convert coupling efficiency to dB
    ce_values = np.array(mf_values, dtype=float)

    # Normalize maximum coupling efficiency to 0 dB
    ce_db = 10 * np.log10(
        np.maximum(ce_values, 1e-12) / np.max(ce_values)
    )

    # Normalize X-axis (peak position = 0)
    optimal_tilt = tilt_values[np.argmax(ce_values)]

    tilt_normalized = tilt_values - optimal_tilt

    # Plot
    plt.figure(figsize=(8, 5))

    plt.plot(
        tilt_normalized,
        ce_db,
        'b-',
        linewidth=1.5,
        label='Coupling Efficiency'
    )

    # 3 dB reference line
    plt.axhline(
        y=-3,
        color='orange',
        linestyle='--',
        linewidth=1,
        label='3 dB Loss'
    )

    plt.xlabel('Fiber lateral Shift (mm)')
    plt.ylabel('Coupling Efficiency (dB)')
    plt.title('Coupling Efficiency vs Fiber lateral Shift (mm)')

    plt.legend()
    plt.grid(True)
    plt.tight_layout()
    plt.show()

    # --------------------------------------------------
    # Restore the original LDE variables and solves
    # --------------------------------------------------

    # Set Surface 4 Radius as a variable
    radiusCell = Surface_4.GetCellAt(int(ZOSAPI.Editors.LDE.SurfaceColumn.Radius))
    radiusCell.MakeSolveVariable()

    # Set Surface 4 Thickness as a variable
    thicknessCell = Surface_4.GetCellAt(int(ZOSAPI.Editors.LDE.SurfaceColumn.Thickness))
    thicknessCell.MakeSolveVariable()

    # Set Surface 6 Parameter 12 to Pickup Chief Ray, Field 1
    ParameterPickup = Surface_6.GetCellAt(12).CreateSolveType(ZOSAPI.Editors.SolveType.PickupChiefRay)
    ParameterPickup._S_PickupChiefRay.Field = 1
    Surface_6.GetCellAt(12).SetSolveData(ParameterPickup)

    # Set Surface 8 Parameter 15 to Pickup Chief Ray, Field 1
    ParameterPickup = Surface_8.GetCellAt(15).CreateSolveType(ZOSAPI.Editors.SolveType.PickupChiefRay)
    ParameterPickup._S_PickupChiefRay.Field = 1
    Surface_8.GetCellAt(15).SetSolveData(ParameterPickup)

    TheSystem.Save()
    # This will clean up the connection to OpticStudio.
    # Note that it closes down the server instance of OpticStudio, so you for maximum performance do not do
    # this until you need to.
    del zos
    zos = None