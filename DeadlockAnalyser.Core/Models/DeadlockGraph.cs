namespace DeadlockAnalyser.Core.Models;

public record DeadlockGraph(string[] Victims, Participant[] Processes, Resource[] Resources);
