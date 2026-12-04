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
        bool equal = Array.IndexOf(args, "-nagoya-android-eight-hour-shifts") >= 0;
        int dayMinutes = Run(gate, 2u, false, equal);
        int nightMinutes = Run(gate, 1u, mixed, equal);
        Console.WriteLine("mixed={0} equal={1} day-id-minutes={2} night-id-minutes={3}", mixed, equal, dayMinutes, nightMinutes);
        return 0;
    }

    private static int Run(MethodInfo gate, uint id, bool night, bool equal)
    {
        int on = 0;
        for (int minute = 0; minute < 24 * 60; minute++)
        {
            var time = new DateTime(2050, 1, 1).AddMinutes(minute);
            bool expected = night ? minute >= 22 * 60 || minute < 6 * 60 : minute >= 7 * 60 && minute < (equal ? 15 : 17) * 60;
            bool actual = (bool)gate.Invoke(null, new object[] { id, time });
            if (actual != expected) throw new Exception("Unexpected shift at " + time.ToString("HH:mm"));
            if (actual) on++;
        }
        return on;
    }
}
