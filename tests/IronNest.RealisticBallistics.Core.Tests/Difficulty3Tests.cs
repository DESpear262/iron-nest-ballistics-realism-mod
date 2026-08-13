using IronNest.RealisticBallistics.Core;

internal static class Difficulty3Tests
{
    public static int Run()
    {
        int count=0; void Yes(bool c,string m){if(!c)throw new InvalidOperationException(m);count++;}
        void Near(double a,double e,double t,string m)=>Yes(Math.Abs(a-e)<=t,$"{m}: expected {e}, got {a}");
        var air = new UniformAtmosphere(new(0,340,Vector3d.Zero));
        var projectile = new FieldProjectile(43,.155,MachDragTable.Zero);
        var integration = new IntegrationOptions(.02,300);
        double lat=40*Math.PI/180, omega=7.292115e-5;

        var north=new CoriolisForceModel(lat,0,omega);
        Vector3d an=north.Acceleration(Vector3d.Zero,new(500,0,0),air.State);
        Yes(an.Y>0,"Northbound near-horizontal fire initially accelerates shot-right/east."); Near(an.Z,0,1e-14,"Northbound horizontal vertical component");
        var south=new CoriolisForceModel(lat,Math.PI,omega);
        Vector3d @as=south.Acceleration(Vector3d.Zero,new(500,0,0),air.State);
        Yes(@as.Y>0,"Southbound near-horizontal fire initially accelerates shot-right/west.");
        Vector3d ae=new CoriolisForceModel(lat,Math.PI/2,omega).Acceleration(Vector3d.Zero,new(500,0,0),air.State);
        Vector3d aw=new CoriolisForceModel(lat,3*Math.PI/2,omega).Acceleration(Vector3d.Zero,new(500,0,0),air.State);
        Yes(ae.Z>0&&aw.Z<0,"East is accelerated upward and west downward."); Near(ae.Z,-aw.Z,1e-14,"East/west vertical symmetry");
        Vector3d eq=new CoriolisForceModel(0,Math.PI/2,omega).Acceleration(Vector3d.Zero,new(500,0,0),air.State);
        Near(eq.Y,0,1e-14,"Equator has no ordinary horizontal deflection"); Yes(eq.Z>0,"Equator retains eastbound vertical component.");
        Vector3d southHem=new CoriolisForceModel(-lat,0,omega).Acceleration(Vector3d.Zero,new(500,0,0),air.State);
        Yes(Math.Sign(southHem.Y)==-Math.Sign(an.Y),"Hemisphere reversal reverses horizontal deflection.");

        var baseEnv=new FieldEnvironment(9.80665,air);
        var zeroRotation=baseEnv with { AdditionalForces=new CoriolisForceModel(lat,0,0) };
        FieldTrajectory d2=FieldBallistics.Simulate(700,.45,0,projectile,baseEnv,integration);
        FieldTrajectory d3zero=FieldBallistics.Simulate(700,.45,0,projectile,zeroRotation,integration);
        Yes(d2.Impact==d3zero.Impact,"Omega zero exactly recovers the non-Coriolis trajectory.");
        var rotating=baseEnv with { AdditionalForces=north };
        FieldTrajectory cor=FieldBallistics.Simulate(700,.45,0,projectile,rotating,integration);
        Yes(cor.CrossrangeMeters>0,"Integrated northbound trajectory deflects right.");
        // A roughly 30 km artillery shot should be metres/tens-of-metres, catching degree/radian and 1000x unit errors.
        Yes(cor.DownrangeMeters>30000 && cor.DownrangeMeters<45000,"Magnitude fixture is a long-range artillery shot.");
        Yes(cor.CrossrangeMeters>1 && cor.CrossrangeMeters<200,"Coriolis magnitude guard excludes millimetres and kilometres.");

        var layers=new LayeredAtmosphere(new[]{new AtmosphereLayer(0,1.2,340,new(0,0,0)),new AtmosphereLayer(1000,1.0,330,new(10,20,0))});
        AtmosphericState mid=layers.Sample(500); Near(mid.DensityKgPerCubicMeter,1.1,1e-12,"Layer density interpolation");
        Near(mid.WindMetersPerSecond.X,5,1e-12,"Layer wind interpolation"); Near(mid.WindMetersPerSecond.Y,10,1e-12,"Layer crosswind interpolation");
        Near(layers.Sample(-1).DensityKgPerCubicMeter,1.2,0,"Layers clamp below"); Near(layers.Sample(2000).DensityKgPerCubicMeter,1.0,0,"Layers clamp above");

        var magnitudes=new ScenarioMagnitudeProfile(.003,.002,3);
        Difficulty3ScenarioState s1=Difficulty3ScenarioFactory.Create(42,500,air,air,"A",magnitudes);
        Difficulty3ScenarioState s2=Difficulty3ScenarioFactory.Create(42,500,air,air,"A",magnitudes);
        Difficulty3ScenarioState s3=Difficulty3ScenarioFactory.Create(43,500,air,air,"A",magnitudes);
        Yes(s1==s2,"Mission seed reproduces persistent true/estimated state."); Yes(s1!=s3,"Different mission seed changes scenario state.");
        Yes(s1.True.MuzzleVelocityMetersPerSecond!=s1.Estimated.MuzzleVelocityMetersPerSecond,"True and estimated muzzle velocities are explicit and distinct.");
        Difficulty3ScenarioState otherLot=Difficulty3ScenarioFactory.Create(42,500,air,air,"B",magnitudes);
        Near(otherLot.True.Gun.FractionalVelocityBias,s1.True.Gun.FractionalVelocityBias,0,"Changing lot preserves weapon bias");
        Yes(otherLot.True.Ammunition.FractionalVelocityBias!=s1.True.Ammunition.FractionalVelocityBias,"Changing lot changes persistent lot bias.");
        Difficulty3ScenarioState leftGun=Difficulty3ScenarioFactory.Create(42,500,air,air,"A",magnitudes,"GunLeft");
        Difficulty3ScenarioState leftGunAgain=Difficulty3ScenarioFactory.Create(42,500,air,air,"A",magnitudes,"GunLeft");
        Difficulty3ScenarioState rightGun=Difficulty3ScenarioFactory.Create(42,500,air,air,"A",magnitudes,"GunRight");
        Yes(leftGun==leftGunAgain,"Gun identity reproduces a barrel's persistent state.");
        Yes(leftGun.True.Gun.FractionalVelocityBias!=rightGun.True.Gun.FractionalVelocityBias,"Left and right barrels have independent persistent bias.");
        var warmer=s1.True with { Gun=s1.True.Gun with { PropellantTemperatureCelsius=s1.True.Gun.PropellantTemperatureCelsius+10 } };
        Yes(warmer.MuzzleVelocityMetersPerSecond>s1.True.MuzzleVelocityMetersPerSecond,"Warmer propellant raises provisional muzzle velocity.");

        var reg=new RegistrationCorrection(100,50,DateTimeOffset.UnixEpoch,"HE",2);
        CorrectedAim aim=reg.Apply(8000,1); Near(aim.RangeMeters,7900,0,"Registration removes observed range error");
        Yes(aim.BearingRadians<1,"Positive shot-right error produces a left bearing correction."); Yes(reg.AppliesTo("he",2)&&!reg.AppliesTo("AP",2),"Registration is scoped by family and charge.");

        var equal=new Difficulty3KnowledgeState(new(air),new(700,0,15),new("A",0));
        FieldFiringSolution sol=Difficulty3Ballistics.SolveEstimated(20000,0,equal,projectile,null,coriolisEnabled:true,
            rightHandSpinDriftEnabled:false,integration:integration,solver:new(ElevationSamples:80));
        Yes(sol.IsReachable,"D3 estimated solver finds a Coriolis solution.");
        FieldTrajectory actual=Difficulty3Ballistics.PropagateTrue(sol.LowArc.ElevationRadians,sol.LowArc.AzimuthRadians,0,equal,projectile,true,false,0,integration);
        Near(actual.DownrangeMeters,20000,.25,"Identical estimated/true state gives solver/propagator range consistency"); Near(actual.CrossrangeMeters,0,.25,"Identical estimated/true state gives solver/propagator deflection consistency");

        FieldTrajectory spin=FieldBallistics.Simulate(500,.5,0,projectile,baseEnv with { AdditionalForces=new EmpiricalSpinDriftForceModel(.001) },integration);
        Yes(spin.CrossrangeMeters>0,"Right-hand empirical rifling drifts shot-right.");
        return count;
    }
}
