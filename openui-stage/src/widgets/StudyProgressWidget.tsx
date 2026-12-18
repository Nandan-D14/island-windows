import React, { useEffect, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { Award, CheckCircle2, Clock } from "lucide-react";
import { subscribeWidgetBus, emitWidgetBus } from "../widgetBus";

export const LiquidStudyProgressWidget = defineComponent({
  name: "LiquidStudyProgressWidget",
  description:
    "Synchronized Study Progress Tracker widget that listens to sibling Focus Timer, Checklist, and Flashcards widgets over the 'study' bus to display live overall completion, quiz mastery, and missed topics for review.",
  props: z.object({
    title: z.string().optional(),
    channel: z.string().optional(),
  }),
  component: ({ props }) => {
    const channel = props.channel || "study";
    const [tasksDone, setTasksDone] = useState(0);
    const [tasksTotal, setTasksTotal] = useState(0);
    const [quizCorrect, setQuizCorrect] = useState(0);
    const [quizTotal, setQuizTotal] = useState(0);
    const [missedTopics, setMissedTopics] = useState<string[]>([]);
    const [sessionMsg, setSessionMsg] = useState("Ready");

    useEffect(() => {
      const unsubscribe = subscribeWidgetBus((ch, p) => {
        if (ch !== channel && ch !== "study" && ch !== "workspace") return;
        if (p.kind === "study_tasks") {
          setTasksDone(Number(p.complete ?? 0));
          setTasksTotal(Number(p.total ?? 0));
        } else if (p.kind === "study_quiz") {
          setQuizCorrect(Number(p.correct ?? 0));
          setQuizTotal(Number(p.total ?? 0));
          if (Array.isArray(p.missedTopics)) {
            setMissedTopics(p.missedTopics.map((x) => String(x)).slice(0, 3));
          }
        } else if (p.kind === "study_session") {
          if (p.status === "running") setSessionMsg("In focus");
          else if (p.status === "paused") setSessionMsg("Paused");
          else if (p.status === "focus_done") setSessionMsg("Focus complete — break ready");
          else if (p.status === "break_started") setSessionMsg("On 5m break");
          else if (p.status === "break_done") setSessionMsg("Break complete");
        }
      });
      emitWidgetBus(channel, { kind: "request_study_snapshot" });
      return unsubscribe;
    }, [channel]);

    const taskPct = tasksTotal > 0 ? Math.round((tasksDone / tasksTotal) * 100) : 0;
    const quizPct = quizTotal > 0 ? Math.round((quizCorrect / quizTotal) * 100) : 0;
    const overall =
      tasksTotal > 0 && quizTotal > 0
        ? Math.round((taskPct + quizPct) / 2)
        : tasksTotal > 0
          ? taskPct
          : quizPct;

    return (
      <div className="aw-root" style={{ padding: "14px 16px", gap: 10 }}>
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <Award className="size-3.5 text-emerald-400" />
            <span className="aw-label">{props.title || "Study Progress"}</span>
          </div>
          <span className="aw-muted-mono island-num">{overall}%</span>
        </div>

        <div style={{ height: 6, borderRadius: 99, background: "rgba(255,255,255,0.12)", overflow: "hidden" }}>
          <div
            style={{
              height: "100%",
              width: `${overall}%`,
              background: "linear-gradient(90deg, #38bdf8, #34d399)",
              transition: "width 240ms ease",
            }}
          />
        </div>

        <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: 8 }}>
          <div style={{ padding: "8px 10px", borderRadius: 12, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.1)" }}>
            <div style={{ fontSize: 10, opacity: 0.6 }} className="flex items-center gap-1"><CheckCircle2 className="size-3 text-emerald-400" /> Topics</div>
            <div className="island-num" style={{ fontSize: 16, fontWeight: 600 }}>{tasksDone}/{tasksTotal || "–"}</div>
          </div>
          <div style={{ padding: "8px 10px", borderRadius: 12, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.1)" }}>
            <div style={{ fontSize: 10, opacity: 0.6 }} className="flex items-center gap-1"><Clock className="size-3 text-sky-400" /> Quiz</div>
            <div className="island-num" style={{ fontSize: 16, fontWeight: 600 }}>{quizCorrect}/{quizTotal || "–"}</div>
          </div>
        </div>

        <div className="aw-row-between" style={{ fontSize: 11, opacity: 0.72 }}>
          <span>{sessionMsg}</span>
          {missedTopics.length > 0 && (
            <button
              type="button"
              className="bar-icon-btn"
              style={{ width: "auto", padding: "0 8px", fontSize: 10.5, color: "#fbbf24" }}
              onClick={() => emitWidgetBus(channel, { kind: "add_task", text: `Review: ${missedTopics[0]}` })}
            >
              + Add "{missedTopics[0].slice(0, 18)}" to tasks
            </button>
          )}
        </div>
      </div>
    );
  },
});
