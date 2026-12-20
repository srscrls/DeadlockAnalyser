namespace DeadlockAnalyser.Core;

public record DeadlockGraph(string[] Victims, Participant[] Processes, Resource[] Resources);
