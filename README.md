## DWSIM-unitops
Custom unit operations for DWSIM

### PEM Electrolyzer Model Behavior in DWSIM

In the standard public version of DWSIM, the **Water Electrolyzer** unit does not support **Dynamic Mode**, which prevents its use in flowsheets that rely on event handling, control logic, or time-dependent simulations.
Our customized model **PEM Electrolyzer** supports dynamic mode. The model uses a set of calibrated coefficients:

| Fit parameter | Value       |
|---------------|-------------|
| a             | −6.525e−04  |
| b             | −5.252e−03  |
| c             | 6.535e−03   |
| d             | 2.7472      |
| e             | 0.603       |
| f             | 3.952       |

These parameters are used inside the internal mathematical formulation of the PEM electrolyzer to compute:

- cell voltage as a function of current density  
- stack voltage based on the Number of Cells
- current
- electrical power consumption

Because of this, the user only provides **Number of Cells** in DWSIM, while all electrical quantities are determined automatically by the fitted model

---

#### Enabling Dynamic Simulation

To make the PEM electrolyzer compatible with Dynamic Mode, two properties of the unit operation were overridden:

```csharp
public override bool SupportsDynamicMode => true;
public override bool HasPropertiesForDynamicMode => true;
```

These overrides simply inform DWSIM that the unit *“knows how to behave”* in dynamic mode and can be used inside a dynamic flowsheet.

---

#### How Dynamic Mode Works in This Implementation

The dynamic version of the PEM electrolyzer uses the same core calculation method as the steady-state version:

```csharp
public override void RunDynamicModel()
{
    Calculate();
}
```

This means:

#### ✔ The electrolyzer does **not accumulate mass or energy over time**  
It behaves identically to the steady-state model in terms of the material and energy balance.

#### ✔ Dynamic Mode is used **only to allow integration with DWSIM’s event and time-dependent simulation system**

In other words, the electrolyzer itself does not introduce dynamic storage terms, but enabling dynamic mode allows:

- event-based triggers  
- dynamic time stepping  
- interaction with other dynamic-mode units  
- control logic  
- scheduling  
- or any workflow that requires simulation as a function of time

---

#### Customization by Users

If needed, researchers can implement their own time-dependent behavior by modifying:

```csharp
public override void RunDynamicModel()
```

This method may be extended to include:

- charge accumulation  
- transient electrical behavior  
- thermal dynamics  
- membrane hydration dynamics  
- or any other physical phenomena relevant to a specific research activity




