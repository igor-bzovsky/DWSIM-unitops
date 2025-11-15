using DWSIM.Interfaces;
using DWSIM.UnitOperations.UnitOperations;
using DWSIM.Thermodynamics.Streams;
using System;
using System.Security.Cryptography;
using DWSIM.SharedClasses;
using DWSIM.Thermodynamics.PropertyPackages;
using System.Linq;
using System.Collections.Generic;
using DWSIM.UnitOperations.Streams;
using Newtonsoft.Json.Linq;
using DWSIM.Interfaces.Enums;
using System.Security.Cryptography.X509Certificates;

namespace DWSIM.UnitOperations.PemElectrolyzer
{
    public class PemElectrolyzer : WaterElectrolyzer
    {
        #region Common constants

        // Faraday constant [C/mol]
        public const double Faraday = 96485.3321;

        // Gas constant [J/mol/K]
        public const double R = 8.314;

        // Number of electrons involved in the water electrolysis
        public const double ElectronsCount = 2;

        // Water activation
        public const double WaterActivation = 1;

        #endregion


        #region Activation overpotential constants (https://doi.org/10.1016/j.enconman.2022.116622)

        // Pre-exponential factor for i0,anode with Tref 55 C [A/cm2]
        public const double PreExponentialFactor = 2160000;

        // Activation energy for anode [J/mol]
        public const double ActivationEnergyAnode = 76000;

        #endregion


        #region Ohmic overpotential constants (https://doi.org/10.1016/j.enconman.2022.116622)

        // Electrode (anode/cathode) thickness [cm]
        public const double ElectrodeThickness = 0.1;

        // Electrode (anode/cathode) resistivity  [Ω*cm] 
        public const double MaterialResistivity = 0.0075;

        // Equivalent membrane thickness [cm]
        public const double MembraneThickness = 0.0322;

        // Membrane humidification level
        public const double MembraneHumidification = 22;

        #endregion


        #region Concentration overpotential constants (https://doi.org/10.1016/j.enconman.2022.116622)

        public const double ChargeTransferCoefficient = 0.5;

        // Limiting current density [A/cm2]
        public const double LimitingCurrentDensity = 6;

        #endregion



        public override bool SupportsDynamicMode => true;
        public override bool HasPropertiesForDynamicMode => true;
        public override string Prefix => "PEME-";

        public PemElectrolyzer() : base() { }

        public override object ReturnInstance(string typename) => new PemElectrolyzer();

        public override string GetDisplayName() => "PEM Electrolyzer";

        public override string GetDisplayDescription() => "PEM Electrolyzer";

        #region Custom Properties
        public double CathodePressure { get; set; } = 3000000;       // Cathode pressure in Pa

        public double WasteHeatUtilization { get; set; } = 0.9;     // Assumed utilizaed waste heat
        #endregion

        public override object CloneXML()
        {
            ICustomXMLSerialization obj = new PemElectrolyzer();
            obj.LoadData(this.SaveData());
            return obj;
        }

        public override void Calculate(object args = null)
        {
            // Initialization
            var msin = GetInletMaterialStream(0);
            var msout1 = GetOutletMaterialStream(0);
            var msout2 = GetOutletMaterialStream(1);

            if (msout2 == null)
            {
                throw new Exception("Please update your model and connect a second outlet stream to this electrolyzer.");
            }

            var esin = GetInletEnergyStream(1);
            var names = msin.Phases[0].Compounds.Keys.ToList();

            var wid = "Water";
            var hid = "Hydrogen";

            var pp = (PropertyPackage)PropertyPackage;
            pp.CurrentMaterialStream = msin;
            

            var T = msin.GetTemperature();

            // Gibbs energy and enthalpy
            var DGf = pp.AUX_DELGig_RT(298.15, T, new string[] { wid, hid, "Oxygen" }, new double[] { -1.0, 1.0, 0.5 }, 0) * 8.314 * T / 1000;
            var DHf = pp.AUX_DELHig_RT(298.15, T, new string[] { wid, hid, "Oxygen" }, new double[] { -1.0, 1.0, 0.5 }, 0) * 8.314 * T / 1000;

            var mw = msin.Phases[0].Compounds[wid].ConstantProperties.Molar_Weight;

            var DHvap = (double)pp.AUX_HVAPi(wid, T) * mw / 1000.0;
            DHf += DHvap;

            var S_water = -203.606 * Math.Log(T / 1000) + 1523.29 * T / 1000 - 3196.413 * Math.Pow(T / 1000, 2) / 2 + 2474.455 * Math.Pow(T / 1000, 3) / 3 - 3.855326 / (2 * Math.Pow(T / 1000, 2)) - 488.7163;
            var S_hydrogen = 33.066178 * Math.Log(T / 1000) - 11.363417 * T / 1000 + 11.432816 * Math.Pow((T / 1000), 2) / 2 - 2.772874 * Math.Pow((T / 1000), 3) / 3 + 0.158558 / (2 * Math.Pow(T / 1000, 2)) + 172.707974;
            var S_oxygen = 31.32234 * Math.Log(T / 1000) - 20.23531 * T / 1000 + 57.86644 * Math.Pow(T / 1000, 2) / 2 - 36.50624 * Math.Pow(T / 1000, 3) / 3 + 0.007374 / (2 * Math.Pow(T / 1000, 2)) + 246.7945;
            DGf = DHf + T * (S_water - (0.5 * S_oxygen + S_hydrogen)) / 1000;


            // Voltage
            var Vrev = DGf * 1000.0 / (2.0 * 96485.3365);
            var Vth = DHf * 1000.0 / (2.0 * 96485.3365);

            ThermoNeutralVoltage = Vth;

            ReversibleVoltage = Vrev;

            // Outlet streams H2 and H2O+O2
            double waterr = 0;
            double h2r = 0;
            double o2r = 0;

            if (NumberOfCells > 0)
            {
                Current = CalculateCurrent(esin.EnergyFlow.GetValueOrDefault(), T - 273.15);
                Voltage = esin.EnergyFlow.GetValueOrDefault() * 1000 / Current;

                ElectronTransfer = Current / 96485.3365 * NumberOfCells;    //mol/s
                Logging.Logger.LogInfo($"----- Electron transfer: {ElectronTransfer}");

                waterr = ElectronTransfer / 4 * 2;  //mol/s
                h2r = ElectronTransfer / 4 * 2;     //mol/s
                o2r = ElectronTransfer / 4;         //mol/s
                CellVoltage = Voltage / NumberOfCells;

                Logging.Logger.LogInfo($"----- h2r: {h2r}");

                if (CellVoltage < Vrev) 
                {
                    throw new Exception("Total Voltage too low.");
                }

                var overV = CellVoltage - Vth;
                WasteHeat = overV * Current * NumberOfCells / 1000;     //kW
            }
            else
            {
                throw new Exception(string.Format("Specify number of cells"));
            }

            Efficiency = (esin.EnergyFlow.GetValueOrDefault() - WasteHeat) / esin.EnergyFlow.GetValueOrDefault();

            var N0 = msin.Phases[0].Compounds.Values.Select(c => c.MolarFlow.GetValueOrDefault()).ToList();
            var Nf = new List<double>(N0);

            int widx = 0;
            int hidx = 0;
            int oidx = 0;

            for (int i = 0; i < N0.Count; i++)
            {
                if (names[i] == wid)
                {
                    widx = i;
                    Nf[i] = N0[i] - waterr;
                    if (Nf[i] < 0.0) throw new Exception(string.Format("Negative {0} molar flow calculated. Increase water rate in inlet stream or reduce power.", wid));
                }
                else if (names[i] == hid)
                {
                    hidx = i;
                    Nf[i] = N0[i] + h2r;
                }
                else if (names[i] == "Oxygen")
                {
                    oidx = i;
                    Nf[i] = N0[i] + o2r;
                }
            }

            // For cathode use CathodePressure
            var P = CathodePressure;

            var NH2 = Nf[hidx];

            var xH2Osat = pp.AUX_PVAPi(wid, T) / P;
            var xH2 = 1 - xH2Osat;
            var Ntot = NH2 / xH2;
            var NH20sat = Ntot - NH2;

            Logging.Logger.LogInfo($"----- NH2: {NH2}");

            msout1.Clear();
            msout1.ClearAllProps();
            msout1.SetOverallCompoundMolarFlow(hid, NH2);
            msout1.SetOverallCompoundMolarFlow(wid, NH20sat);
            msout1.SetPressure(P);
            msout1.SetTemperature(T);
            msout1.SetFlashSpec("PT");
            msout1.Calculate();
            msout1.SetMassEnthalpy(msout1.GetMassEnthalpy());
            msout1.SetFlashSpec("PH");

            msout1.AtEquilibrium = false;

            // For anode use anode pressure (assumed to be equal to inlet stream pressure)
            P = msin.GetPressure();

            Nf[hidx] = 0.0;
            Nf[widx] -= NH20sat;

            if (Nf[widx] < 0.0) throw new Exception("Negative Water molar flow calculated. Increase water rate in inlet stream or reduce power.");

            msout2.Clear();
            msout2.ClearAllProps();
            msout2.SetOverallComposition(Nf.Select(x => x * (1/Nf.Sum())).ToArray());
            msout2.SetMolarFlow(Nf.Sum());
            msout2.SetPressure(P);
            msout2.SetTemperature(T);
            msout2.SetFlashSpec("PT");
            msout2.Calculate();
            msout2.SetMassEnthalpy(msout2.GetMassEnthalpy() + (1 - WasteHeatUtilization) * WasteHeat / msin.GetMassFlow());
            msout2.SetFlashSpec("PH");

            msout2.AtEquilibrium = false;
        }

        public override void RunDynamicModel()
        {
            Calculate();
        }

        #region Helpers
        private MaterialStream GetInletMaterialStream(int index)
        {
            var inputConnector = GraphicObject.InputConnectors[index];
            if (!inputConnector.IsAttached) return null;

            var objectName = inputConnector.AttachedConnector.AttachedFrom.Name;
            return FlowSheet.SimulationObjects[objectName] as MaterialStream;
        }

        private MaterialStream GetOutletMaterialStream(int index)
        {
            var outputConnector = GraphicObject.OutputConnectors[index];
            if (!outputConnector.IsAttached) return null;

            var objectName = outputConnector.AttachedConnector.AttachedTo.Name;
            return FlowSheet.SimulationObjects[objectName] as MaterialStream;
        }

        private EnergyStream GetInletEnergyStream(int index)
        {
            var inputConnector = GraphicObject.InputConnectors[index];
            if (!inputConnector.IsAttached) return null;

            var objectName = inputConnector.AttachedConnector.AttachedFrom.Name;
            return FlowSheet.SimulationObjects[objectName] as EnergyStream;
        }

        private double Asinh(double x)
        {
            return Math.Log(x + Math.Sqrt(x * x + 1));
        }

        private double[] LinSpace(double min, double max, int length)
        {
            double step = (max - min) / (length - 1);
            double[] result = new double[length];
            for (int i = 0; i < length; i++)
            {
                result[i] = min + step * i;
            }
            return result;
        }

        #endregion

        #region Cell voltage

        /// <summary>
        /// Calculate cell voltage
        /// </summary>
        /// <param name="gibbsEnergy">Gibbs energy [kJ/mol], temperature dependent (calculated for T)</param>
        /// <param name="T">Operating temperature [K]</param>
        /// <param name="anodePressure">Anode pressure [bar]</param>
        /// <param name="cathodePressure">Cathode pressure [bar]</param>
        /// <param name="i">Operating current density [A/cm2]</param>
        /// <returns>Cell voltage [V]</returns>
        private double CalculateCellVoltage(double gibbsEnergy, double T, double anodePressure, double cathodePressure, double i)
        {
            var openCircuitVoltage = CalculateOpenCircuitVoltage(gibbsEnergy, T, anodePressure, cathodePressure);
            var activationOverpotential = CalculateActivationOverpotential(T, i);
            var ohmicOverpotential = CalculateOhmicOverpotential(T, i);
            var concentrationOverpotential = CalculateConcentrationOverpotential(T, i);

            return openCircuitVoltage + activationOverpotential + ohmicOverpotential + concentrationOverpotential;
        }

        /// <summary>
        /// Calculate open-circuit voltage
        /// </summary>
        /// <param name="gibbsEnergy">Gibbs energy [kJ/mol], temperature dependent (calculated for T)</param>
        /// <param name="T">Operating temperature [K]</param>
        /// <param name="anodePressure">Anode pressure [bar]</param>
        /// <param name="cathodePressure">Cathode pressure [bar]</param>
        /// <returns>Open-circuit voltage [V]</returns>
        private double CalculateOpenCircuitVoltage(double gibbsEnergy, double T, double anodePressure, double cathodePressure)
        {
            var reversibleVoltage = CalculateReversibleVoltage(gibbsEnergy);
            return reversibleVoltage + R * T / (ElectronsCount * Faraday) * Math.Log(cathodePressure * Math.Sqrt(anodePressure) / WaterActivation);
        }

        /// <summary>
        /// Calculate reversible voltage
        /// </summary>
        /// <param name="gibbsEnergy">Gibbs energy [kJ/mol], temperature dependent</param>
        /// <returns></returns>
        private double CalculateReversibleVoltage(double gibbsEnergy)
        {
            return gibbsEnergy * 1000 / (ElectronsCount * Faraday);
        }

        /// <summary>
        /// Calculate exchange current density (https://doi.org/10.1016/j.enconman.2022.116622 p.6)
        /// </summary>
        /// <param name="T">Operating temperature [K]</param>
        /// <param name="E">Activation energy of the reaction [J/mol]</param>
        /// <returns></returns>
        private double CalculateExchangeCurrentDensity(double T, double E)
        {
            var exchangeCurrentDensity = PreExponentialFactor * Math.Exp(-E/(R * T));
            return exchangeCurrentDensity;
        }

        /// <summary>
        /// Calculate activation overpotential. Cathode activation overpotential is neglected (https://doi.org/10.1016/j.enconman.2022.116622 p.6) 
        /// </summary>
        /// <param name="T">Operating temperature [K]</param>
        /// <param name="i">Operating current density [A/cm2]</param>
        /// <returns>Activation overpotential [V]</returns>
        private double CalculateActivationOverpotential(double T, double i)
        {
            var iAnode = CalculateExchangeCurrentDensity(T, ActivationEnergyAnode);
            var activationOverpotentialAnode = (R * T / Faraday) * Asinh(i / (2 * iAnode));
            return activationOverpotentialAnode;
        }

        /// <summary>
        /// Calculate membrane resistivity
        /// </summary>
        /// <param name="T">Operating temperature [K]</param>
        /// <returns>Membrane resistivity [Ω*cm]</returns>
        private double CalculateMembraneResistivity(double T)
        {
            var resistivity = (0.005139 * MembraneHumidification - 0.00326) * Math.Exp(1268 * (1.0 / 303.0 - 1.0 / T));
            return resistivity;
        }

        /// <summary>
        /// Calculate ohmic overpotential 
        /// </summary>
        /// <param name="T">Operating temperature [K]</param>
        /// <param name="i">Operating current density [A/cm2]</param>
        /// <returns>Ohmic overpotential [V]</returns>
        private double CalculateOhmicOverpotential(double T, double i)
        {
            var membraneResistivity = CalculateMembraneResistivity(T);
            var ohmicOverpotential = ElectrodeThickness * MaterialResistivity * i + ElectrodeThickness * MaterialResistivity * i + MembraneThickness * i / membraneResistivity;
            return ohmicOverpotential;
        }

        /// <summary>
        /// Calculate concentration overpotential 
        /// </summary>
        /// <param name="T">Operating temperature [K]</param>
        /// <param name="i">Operating current density [A/cm2]</param>
        /// <returns>Concentration overpotential [V]</returns>
        private double CalculateConcentrationOverpotential(double T, double i)
        {
            var concentrationOverpotential = (R * T / (ChargeTransferCoefficient * ElectronsCount * Faraday)) * Math.Log(LimitingCurrentDensity / (LimitingCurrentDensity - i));
            return concentrationOverpotential;
        }

        private double CalculateThermoneutralVoltage()
        {
            throw new NotImplementedException();
        }
        #endregion

        #region Gibbs energy and enthalpy

        public double CalculateEnthalpyOfFormation(PropertyPackage pp, double T, double waterMolarWeight)
        {
            var deltaHf = pp.AUX_DELHig_RT(298.15, T, new string[] { "Water", "Hydrogen", "Oxygen" }, new double[] { -1.0, 1.0, 0.5 }, 0) * R * T / 1000;
            var deltaHvap = (double)pp.AUX_HVAPi("Water", T) * waterMolarWeight / 1000.0;
            deltaHf += deltaHvap;
            return deltaHf;
        }

        public double CalculateGibbsEnergyOfFormation(PropertyPackage pp, double T, double deltaHf)
        {
            var deltaGf = pp.AUX_DELGig_RT(298.15, T, new string[] { "Water", "Hydrogen", "Oxygen" }, new double[] { -1.0, 1.0, 0.5 }, 0) * 8.314 * T / 1000;
            var S_water = -203.606 * Math.Log(T / 1000) + 1523.29 * T / 1000 - 3196.413 * Math.Pow(T / 1000, 2) / 2 + 2474.455 * Math.Pow(T / 1000, 3) / 3 - 3.855326 / (2 * Math.Pow(T / 1000, 2)) - 488.7163;
            var S_hydrogen = 33.066178 * Math.Log(T / 1000) - 11.363417 * T / 1000 + 11.432816 * Math.Pow((T / 1000), 2) / 2 - 2.772874 * Math.Pow((T / 1000), 3) / 3 + 0.158558 / (2 * Math.Pow(T / 1000, 2)) + 172.707974;
            var S_oxygen = 31.32234 * Math.Log(T / 1000) - 20.23531 * T / 1000 + 57.86644 * Math.Pow(T / 1000, 2) / 2 - 36.50624 * Math.Pow(T / 1000, 3) / 3 + 0.007374 / (2 * Math.Pow(T / 1000, 2)) + 246.7945;
            deltaGf = deltaHf + T * (S_water - (0.5 * S_oxygen + S_hydrogen)) / 1000;
            return deltaGf;
        }

        #endregion

        #region Polarization
        public double [,] GetPolarizationCurve(PropertyPackage propertyPackage, MaterialStream msin, double T, double[] currentDensities, double anodePressure, double cathodePressure)
        {
            propertyPackage.CurrentMaterialStream = msin;
            var waterMolarWeight = msin.Phases[0].Compounds["Water"].ConstantProperties.Molar_Weight;
            var deltaHf = CalculateEnthalpyOfFormation(propertyPackage, T, waterMolarWeight);
            var deltaGf = CalculateGibbsEnergyOfFormation(propertyPackage, T, deltaHf);
            
            double[,] polarizationCurve = new double[currentDensities.Length, 2];

            for (int i = 0; i < currentDensities.Length; i++)
            {
                var cellVoltage = CalculateCellVoltage(deltaGf, T, anodePressure, cathodePressure, currentDensities[i]);
                polarizationCurve[i, 0] = currentDensities[i];
                polarizationCurve[i, 1] = cellVoltage;
            }

            return polarizationCurve;
        }

        private double CalculateCurrent(double energyFlow, double T)
        {
            /*var current = -4.10767685e-05 * Math.Pow(energyFlow, 2) + (-4.88563134e-03) * Math.Pow(T, 2) + 1.64507154e-03 * energyFlow * T + 6.88249937e-01 * energyFlow + 5.55426508e-01 * T + 5.56751653;*/

            var current = -6.52539994e-04 * Math.Pow(energyFlow, 2) + (-5.25200935e-03) * Math.Pow(T, 2) + 6.53524040e-03 * energyFlow * T + 2.74715495 * energyFlow + 6.03040405e-01 * T + 3.95206630;
            return current;
        }
        #endregion

        #region Material Balance
        private double CalculateElectronTransfer(double current)
        {
            var electronTransfer = current / Faraday * NumberOfCells;                   //mol/s
            return electronTransfer;
        }

        private double CalculateHydrogenMolarFlow(double electronTransfer)
        {
            var hydrogenMolarFlow = electronTransfer / 4 * 2;
            return hydrogenMolarFlow;
        }

        private double CalculateOxygenMolarFlow(double electronTransfer)
        {
            var hydrogenMolarFlow = electronTransfer / 4;
            return hydrogenMolarFlow;
        }

        private double CalculateMinimumWaterMolarFlow(double electronTransfer)
        {
            var hydrogenMolarFlow = electronTransfer / 4 * 2;
            return hydrogenMolarFlow;
        }

        private double CalculateElectroOsmoticDrag(double current)
        {
            var nd = 0.0029 * Math.Pow(MembraneHumidification, 2) + 0.05 * MembraneHumidification - 3.4 * Math.Pow(10, -19);
            var eod = nd * current * NumberOfCells / Faraday;
            return eod;
        }
        #endregion
    }
}
