using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Run in an isolated Unity project with the runtime scripts and plugins copied in.
[InitializeOnLoad]
public static class CompletionSmoke
{
    static readonly Stack<IEnumerator> Stack = new Stack<IEnumerator>();
    static double started;
    static int checks;
    static QuestSession session;
    static AIAssistantBrain brain;
    static int completed;
    static int stagesCompleted;

    static CompletionSmoke()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("CompletionSmoke", false)) return;
            SessionState.SetBool("CompletionSmoke", false);
            Stack.Push(RunChecks());
            started = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
        };
    }

    public static void Run()
    {
        SessionState.SetBool("CompletionSmoke", true);
        EditorApplication.EnterPlaymode();
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup - started > 60) throw new Exception("Completion checks timed out");
            if (Stack.Count == 0)
            {
                Debug.Log($"COMPLETION CHECKS PASSED: {checks}");
                EditorApplication.update -= Tick;
                EditorApplication.Exit(0);
                return;
            }
            if (!Stack.Peek().MoveNext()) { (Stack.Pop() as IDisposable)?.Dispose(); return; }
            if (Stack.Peek().Current is IEnumerator child) Stack.Push(child);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(1);
        }
    }

    static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception(description);
        checks++;
        Debug.Log("PASS: " + description);
    }

    static IEnumerator CloseQuestion()
    {
        brain.SkipOralCheck();
        while (brain.OralPhase != OralCheckPhase.Completed) yield return null;
        Check(!session.IsCompleted, "grading/skip result must remain visible before completion");
        brain.DismissOralResult();
    }

    static IEnumerator RunChecks()
    {
        var host = new GameObject("Completion smoke");
        host.SetActive(false);
        session = host.AddComponent<QuestSession>();
        var bubble = host.AddComponent<AIAssistantSpeechBubble>();
        brain = host.AddComponent<AIAssistantBrain>();
        brain.session = session;
        brain.bubble = bubble;
        brain.announceStages = false;
        brain.playQuestScenario = false;
        brain.explainDockingWithLlm = false;
        host.SetActive(true);
        // Keep narration out of these state-transition checks.
        brain.bubble = null;
        session.OnQuestCompleted += _ => completed++;
        session.OnStageCompleted += _ => stagesCompleted++;
        var quest = ScriptableObject.CreateInstance<QuestDefinition>();
        quest.questId = "completion_smoke";
        quest.oralCheck.enabled = true;
        quest.oralCheck.question = "Why did it work?";
        quest.oralCheck.criteria = "Connect structure to function.";

        session.StartQuest(quest);
        session.CompleteVerifiedQuest(quest.questId);
        Check(session.IsCompletionPending && brain.IsOralCheckActive && !session.IsCompleted,
            "immediate completion starts a question and defers completion");
        Check(completed == 0 && stagesCompleted == 0, "no completion events before review");
        int run = brain.OralRunId;
        session.CompleteVerifiedQuest(quest.questId);
        var stage = session.CurrentStage;
        session.CompleteCurrentStage();
        Check(session.CurrentStage == stage && session.IsCompletionPending,
            "stage completion cannot interrupt a pending final question");
        Check(brain.OralRunId == run, "duplicate completion does not start another question");
        yield return null;
        var panel = UnityEngine.Object.FindFirstObjectByType<OralCheckPanel>();
        Check(panel.GetComponent<CanvasGroup>().alpha == 0, "note stays hidden before the oral introduction finishes");
        while (!brain.IsOralNoteReady) yield return null;
        yield return null;
        Check(panel.GetComponent<CanvasGroup>().alpha == 1, "note opens after the oral introduction");
        yield return CloseQuestion();
        Check(session.IsCompleted && completed == 1 && stagesCompleted == 1, "closing result completes once");
        session.CompleteCurrentStage();
        session.CompleteVerifiedQuest(quest.questId);
        Check(completed == 1, "repeated finalization cannot duplicate completion");

        session.StartQuest(quest);
        session.JumpToStage(QuestManagerSpatialUI.QuestStage.Quest5_Verification);
        session.CompleteCurrentStage();
        Check(brain.IsOralCheckActive && !session.IsCompleted, "last-stage completion uses the same question gate");
        yield return CloseQuestion();
        Check(completed == 2, "last-stage path completes after review");

        session.StartQuest(quest);
        var compound = new CompoundData { id = "corrector", completes_stage = false };
        brain.ReportDockingResult(new DockingResult { Outcome = DockingOutcome.Success, Compound = compound });
        Check(!brain.IsOralCheckActive, "partial CFTR success does not start final review");
        compound.completes_stage = true;
        brain.ReportDockingResult(new DockingResult { Outcome = DockingOutcome.Success, Compound = compound });
        Check(brain.IsOralCheckActive, "terminal docking success starts the shared question");
        yield return CloseQuestion();
        Check(!session.IsCompleted, "review alone does not complete an unverified case");
        run = brain.OralRunId;
        session.CompleteVerifiedQuest(quest.questId);
        Check(session.IsCompleted && brain.OralRunId == run, "previously reviewed question is not repeated");

        session.StartQuest(quest);
        session.CompleteVerifiedQuest(quest.questId);
        brain.ResetConversation();
        brain.DismissOralResult();
        Check(!session.IsCompleted && !session.IsCompletionPending, "cancel does not complete a case");
        session.CompleteVerifiedQuest(quest.questId);
        Check(brain.IsOralCheckActive, "completion after cancellation asks again");
        run = brain.OralRunId;
        session.StartQuest(quest);
        brain.DismissOralResult();
        Check(!session.IsCompleted && !session.IsCompletionPending, "same-case restart discards old pending completion");
        session.CompleteVerifiedQuest(quest.questId);
        Check(brain.OralRunId > run && brain.IsOralCheckActive, "restarted case gets a fresh question");
        yield return CloseQuestion();

        session.StartQuest(quest);
        session.CompleteVerifiedQuest(quest.questId);
        while (!brain.IsAwaitingOralAnswer) yield return null;
        brain.SubmitOralAnswer("The shape fits the changed pocket.");
        while (brain.OralPhase != OralCheckPhase.Completed) yield return null;
        Check(brain.OralOutcome == OralCheckOutcome.Unavailable && !session.IsCompleted,
            "offline grading still accepts an answer and shows a result before completion");
        brain.DismissOralResult();
        Check(session.IsCompleted, "offline grading result can complete the case");

        session.StartQuest(quest);
        session.CompleteVerifiedQuest("another_case");
        Check(!session.IsCompletionPending && !brain.IsOralCheckActive, "stale case id is ignored");
        session.CompleteCurrentStage();
        Check(!session.IsCompletionPending && !brain.IsOralCheckActive, "intermediate stage remains independent");
        quest.oralCheck.enabled = false;
        session.CompleteVerifiedQuest(quest.questId);
        Check(session.IsCompleted, "explicitly disabled question permits completion");
        UnityEngine.Object.Destroy(host);
        UnityEngine.Object.Destroy(quest);
    }
}
