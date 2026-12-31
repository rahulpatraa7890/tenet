if (args.Length > 0 && args[0] == "console") { Console.Out.Flush(); Console.Error.Flush(); }
if (args.Length > 0 && args[0] == "task") { ((IAsyncResult)Task.Run(async () => { await Task.Yield(); return 0; })).AsyncWaitHandle.WaitOne(1000); }
if (args.Length > 0 && args[0] == "icu") { _ = "aB".ToUpper(new System.Globalization.CultureInfo("en-US")); _ = string.Compare("a", "b", new System.Globalization.CultureInfo("en-US"), System.Globalization.CompareOptions.IgnoreCase); }
return 0;
