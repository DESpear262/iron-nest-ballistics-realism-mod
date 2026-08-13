using IronNest.RealisticBallistics.Core;

internal static class FieldBallisticsTests
{
    public static int Run()
    {
        int count=0; void Yes(bool c,string m){if(!c)throw new InvalidOperationException(m);count++;}
        void Near(double a,double e,double t,string m){Yes(Math.Abs(a-e)<=t,$"{m}: expected {e}, got {a}");}
        var vacuumAir=new UniformAtmosphere(new(0,340,Vector3d.Zero));
        var env=new FieldEnvironment(9.80665,vacuumAir); var p=new FieldProjectile(43,.155,MachDragTable.Zero);
        FieldTrajectory numerical=FieldBallistics.Simulate(500,Math.PI/6,0,p,env,new(.02,200));
        FlatGroundTrajectory analytic=VacuumBallistics.EvaluateFlatGroundLaunch(500,Math.PI/6,VacuumEnvironment.EarthStandard);
        Yes(numerical.HasImpact,"Vacuum numerical shot impacts."); Near(numerical.DownrangeMeters,analytic.RangeMeters,.02,"L2 zero drag reduces to L1 range"); Near(numerical.Impact.TimeSeconds,analytic.TimeOfFlightSeconds,.001,"L2 zero drag reduces to L1 TOF"); Near(numerical.CrossrangeMeters,0,1e-10,"Zero wind has zero lateral displacement");
        FieldTrajectory coarse=FieldBallistics.Simulate(500,Math.PI/6,0,p,env,new(.04,200));
        FieldTrajectory fine=FieldBallistics.Simulate(500,Math.PI/6,0,p,env,new(.01,200));
        Yes(Math.Abs(fine.DownrangeMeters-analytic.RangeMeters)<=Math.Abs(coarse.DownrangeMeters-analytic.RangeMeters)+1e-6,"RK4 converges as timestep decreases.");
        var std0=new FieldEnvironment(9.80665,new StandardAtmosphere(Vector3d.Zero));
        var dragP=new FieldProjectile(43,.155,MachDragTable.ProvisionalG7Like);
        FieldProjectile catalogProjectile=FieldProjectile.FromProfile(new ProvisionalProjectileCatalog().Resolve("HE").Profile);
        Yes(catalogProjectile.IsValid,"Catalog profile adapts to field projectile.");
        FieldTrajectory dragged=FieldBallistics.Simulate(500,Math.PI/6,0,dragP,std0,new(.02,200));
        Yes(dragged.HasImpact,"Drag shot impacts."); Yes(dragged.DownrangeMeters<numerical.DownrangeMeters,"Positive drag shortens range."); Yes(dragged.Impact.VelocityMetersPerSecond.Magnitude<numerical.Impact.VelocityMetersPerSecond.Magnitude,"Positive drag lowers terminal speed.");
        FieldTrajectory plus=FieldBallistics.Simulate(500,Math.PI/6,0,dragP,new FieldEnvironment(9.80665,new StandardAtmosphere(new(0,10,0))),new(.02,200));
        FieldTrajectory minus=FieldBallistics.Simulate(500,Math.PI/6,0,dragP,new FieldEnvironment(9.80665,new StandardAtmosphere(new(0,-10,0))),new(.02,200));
        Yes(plus.CrossrangeMeters*minus.CrossrangeMeters<0,"Opposite crosswinds reverse lateral displacement.");
        AtmosphericState sea=new StandardAtmosphere(Vector3d.Zero).Sample(0), high=new StandardAtmosphere(Vector3d.Zero).Sample(5000);
        Yes(sea.DensityKgPerCubicMeter>high.DensityKgPerCubicMeter,"ISA density decreases with altitude."); Yes(sea.SpeedOfSoundMetersPerSecond>high.SpeedOfSoundMetersPerSecond,"ISA sound speed decreases through troposphere.");
        var table=new MachDragTable(new[]{new DragTablePoint(0,0.1),new DragTablePoint(1,0.3)}); Near(table.CdAt(.5),.2,1e-12,"Cd interpolation");
        FieldFiringSolution solution=FieldFiringSolver.Solve(12000,500,dragP,std0,new(.02,200),new(ElevationSamples:60));
        Yes(solution.IsReachable,"Numerical inverse finds reachable target."); Yes(solution.HighArc.ElevationRadians>solution.LowArc.ElevationRadians,"Inverse returns low and high arcs."); Near(solution.LowArc.Trajectory.DownrangeMeters,12000,.25,"Low arc forward validation"); Near(solution.HighArc.Trajectory.DownrangeMeters,12000,.25,"High arc forward validation");
        FieldFiringSolution impossible=FieldFiringSolver.Solve(100000,500,dragP,std0,new(.02,200),new(ElevationSamples:40)); Yes(impossible.Status==FieldSolutionStatus.Unreachable,"Inverse reports unreachable explicitly.");
        DispersedLaunch d1=ShotDispersion.Apply(500,.5,0,new LaunchDispersion(2,.001,.002),42), d2=ShotDispersion.Apply(500,.5,0,new LaunchDispersion(2,.001,.002),42),d3=ShotDispersion.Apply(500,.5,0,new LaunchDispersion(2,.001,.002),43);
        Yes(d1==d2,"Seeded dispersion is deterministic."); Yes(d1!=d3,"Different shot seeds vary dispersion.");
        return count;
    }
}
