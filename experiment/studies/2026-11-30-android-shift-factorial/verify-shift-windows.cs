using System;
using System.IO;
using System.Reflection;

static class Verify
{
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs missing)
        {
            string assemblyName = new AssemblyName(missing.Name).Name;
            string local = Path.Combine(args[0], assemblyName + ".dll");
            if (File.Exists(local)) return Assembly.LoadFrom(local);
            if (AssemblyName.GetAssemblyName(args[1]).Name == assemblyName) return Assembly.LoadFrom(args[1]);
            return null;
        };
        var assembly = Assembly.LoadFrom(args[2]);
        var policy = assembly.GetType("NagoyaRoadDelivery.AndroidLifePilot", true);
        var gate = policy.GetMethod("IsDeliveryShift", BindingFlags.Static | BindingFlags.NonPublic);
        bool mixed = Array.IndexOf(args, "-nagoya-android-shift-night") >= 0;
        bool eight = Array.IndexOf(args, "-nagoya-android-eight-hour-shifts") >= 0;
        bool ten = Array.IndexOf(args, "-nagoya-android-ten-hour-shifts") >= 0;
        if (eight && ten) throw new Exception("Two shift modes selected");
        int dayMinutes = Run(gate, 2u, false, eight ? 15 : 17);
        int nightMinutes = Run(gate, 1u, mixed, mixed ? (ten ? 8 : 6) : (eight ? 15 : 17));
        Console.WriteLine("mixed={0} hours={1} day-id-minutes={2} comparison-id-minutes={3}", mixed, eight ? "8" : (ten ? "10" : "legacy"), dayMinutes, nightMinutes);
        return 0;
    }

    private static int Run(MethodInfo gate, uint id, bool night, int endHour)
    {
        int on = 0;
        for (int minute = 0; minute < 24 * 60; minute++)
        {
            var time = new DateTime(2050, 1, 1).AddMinutes(minute);
            bool expected = night ? minute >= 22 * 60 || minute < endHour * 60 : minute >= 7 * 60 && minute < endHour * 60;
            bool actual = (bool)gate.Invoke(null, new object[] { id, time });
            if (actual != expected) throw new Exception("Unexpected shift at " + time.ToString("HH:mm"));
            if (actual) on++;
        }
        return on;
    }
}

