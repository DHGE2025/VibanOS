using VibanOS.Cli.Commands;

namespace VibanOS.Cli
{
    /// <summary>
    /// Alle Befehle der Shell. Neue Befehle hier mit einer Zeile eintragen.
    /// Bewusst von Hand: Im COSMOS-Kernel gibt es keine Reflection, die Befehle selbst finden könnte.
    /// </summary>
    public static class CommandList
    {
        public static void RegisterAll(Shell shell)
        {
            // System (VIB-1)
            shell.Register(new HelpCommand());
            shell.Register(new EchoCommand());
            shell.Register(new ClearCommand());
            shell.Register(new NotifyCommand()); // Mitteilungen (VIB-34)
            shell.Register(new TimeCommand());
            shell.Register(new RebootCommand());
            shell.Register(new ShutdownCommand());

            // Dateisystem (VIB-2)
            shell.Register(new LsCommand());
            shell.Register(new CdCommand());
            shell.Register(new PwdCommand());
            shell.Register(new MkdirCommand());
            shell.Register(new TouchCommand());
            shell.Register(new CatCommand());
            shell.Register(new WriteCommand());
            shell.Register(new EditCommand()); // Texteditor (VIB-29)
            shell.Register(new RmCommand());
            shell.Register(new CpCommand());
            shell.Register(new MvCommand());
            shell.Register(new ChmodCommand());
            shell.Register(new ChownCommand());
            shell.Register(new DfCommand());
            shell.Register(new FormatCommand());

            // Filter für Pipes und Umleitung (VIB-24)
            shell.Register(new GrepCommand());
            shell.Register(new WcCommand());
            shell.Register(new HeadCommand());
            shell.Register(new TailCommand());
            shell.Register(new SortCommand());

            // Prozesse (VIB-3)
            shell.Register(new PsCommand());
            shell.Register(new StartCommand());
            shell.Register(new KillCommand());
            shell.Register(new BlockCommand());
            shell.Register(new UnblockCommand());
            shell.Register(new ContextCommand());

            // Scheduling (VIB-15)
            shell.Register(new SchedCommand());
            shell.Register(new QuantumCommand());
            shell.Register(new NiceCommand());
            shell.Register(new SchedStatCommand());
            shell.Register(new SchedTestCommand());

            // Synchronisation und Deadlocks (VIB-8)
            shell.Register(new LocksCommand());
            shell.Register(new DeadlockCommand());
            shell.Register(new BankerCommand());
            shell.Register(new ProdconsCommand());

            // Nachrichten (VIB-13)
            shell.Register(new MsgCommand());
            shell.Register(new MailboxCommand());
            shell.Register(new IpcDemoCommand());

            // Speicher (VIB-5)
            shell.Register(new MemCommand());
            shell.Register(new FramesCommand());
            shell.Register(new AllocCommand());
            shell.Register(new PageTableCommand());
            shell.Register(new FreeCommand());
            shell.Register(new TranslateCommand());

            // Fragmentierung (VIB-6)
            shell.Register(new MallocCommand());
            shell.Register(new MfreeCommand());
            shell.Register(new MemmapCommand());
            shell.Register(new StrategyCommand());
            shell.Register(new FragstatCommand());
            shell.Register(new CompactCommand());
            shell.Register(new FragtestCommand());

            // Speicherschutz (VIB-7)
            shell.Register(new ProtectCommand());
            shell.Register(new PeekCommand());
            shell.Register(new PokeCommand());
            shell.Register(new MemlogCommand());
            shell.Register(new ShareCommand());
            shell.Register(new MemdemoCommand());

            // Nutzer (VIB-16)
            shell.Register(new WhoamiCommand());
            shell.Register(new UsersCommand());
            shell.Register(new UseraddCommand());
            shell.Register(new UserdelCommand());
            shell.Register(new PasswdCommand());
            shell.Register(new SuCommand());
            shell.Register(new LoginCommand());
            shell.Register(new LogoutCommand());

            // Gruppen und Rechte (VIB-17)
            shell.Register(new GroupsCommand());
            shell.Register(new GroupaddCommand());
            shell.Register(new GroupdelCommand());
            shell.Register(new UsermodCommand());
            shell.Register(new PermsCommand());
            shell.Register(new SudoCommand());

            // Treiber, Systemaufrufe, Interrupts (VIB-9, VIB-10, VIB-11, VIB-14)
            shell.Register(new DriversCommand());
            shell.Register(new DriverCommand());
            shell.Register(new InbCommand());
            shell.Register(new OutbCommand());
            shell.Register(new BeepCommand());
            shell.Register(new SendCommand());
            shell.Register(new ReceiveCommand());
            shell.Register(new ChatCommand());
            shell.Register(new SyscallsCommand());
            shell.Register(new StraceCommand());
            shell.Register(new SyscallCommand());
            shell.Register(new InterruptsCommand());
            
            // Interrupts (VIB-14)
            shell.Register(new UptimeCommand());
            shell.Register(new SignalCommand());
            shell.Register(new SliceCommand());

            // Skripte (VIB-28)
            shell.Register(new ShCommand());
            shell.Register(new SleepCommand());
            shell.Register(new PresentationCommand());
            shell.Register(new SetCommand());

            // Netzwerk (VIB-23)
            shell.Register(new IfconfigCommand());
            shell.Register(new PingCommand());
        }
    }
}
