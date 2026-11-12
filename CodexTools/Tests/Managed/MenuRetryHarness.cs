namespace BannerlordAnimationRender.Tests
{
    public static class MenuRetryHarness
    {
        public static int Run()
        {
            int passed = 0;
            System.Action<bool, string> check = (ok, name) => {
                if (!ok) throw new System.Exception(name);
                passed++; System.Console.WriteLine("PASS: " + name);
            };
            foreach (int failure in new[] { 0, -1, -2, -3, -4 })
                check(MenuRetryPolicy.ShouldInitialize(true, true, true, true, failure),
                    "previously configured menu can recover from state " + failure);
            check(!MenuRetryPolicy.ShouldInitialize(true, true, true, true, 1), "pending initialization is not duplicated");
            check(!MenuRetryPolicy.ShouldInitialize(true, true, true, true, 2), "installed menu/panel is not reconfigured");
            check(MenuRetryPolicy.ShouldInitialize(true, true, true, false, 1), "incomplete callback configuration can finish");
            foreach (int state in new[] { 0, 1, 2, -3 })
            {
                check(!MenuRetryPolicy.ShouldInitialize(false, true, true, false, state), "client cannot retry " + state);
                check(!MenuRetryPolicy.ShouldInitialize(true, false, true, false, state), "unsupported native cannot retry " + state);
                check(!MenuRetryPolicy.ShouldInitialize(true, true, false, false, state), "unload rejects retry " + state);
            }
            return passed;
        }
    }
}
