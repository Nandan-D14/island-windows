import { useWidgetState } from "../widgetState";
import React, { useEffect, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { ChevronLeft, ChevronRight, RotateCw, CheckCircle2, XCircle, Sparkles } from "lucide-react";
import { emitWidgetBus } from "../widgetBus";

export const LiquidFlashcardsWidget = defineComponent({
  name: "LiquidFlashcardsWidget",
  description:
    "Interactive 3D-flipping Flashcards & Multiple-Choice Quiz widget with mastery progress tracking, missed-question review queue, and live study workspace bus sync.",
  props: z.object({
    title: z.string(),
    cards: z.array(
      z.object({
        front: z.string(),
        back: z.string(),
        choices: z.array(z.string()).optional(),
        answerIndex: z.number().optional(),
      })
    ),
    channel: z.string().optional(),
  }),
  component: ({ props }) => {
    const channel = props.channel || "study";
    const cards = props.cards && props.cards.length > 0 ? props.cards : [{ front: "No cards", back: "Add cards to study." }];
    const deck = JSON.stringify(cards);
    const [idx, setIdx] = useWidgetState("FlashcardsWidget.idx", 0, deck);
    const [flipped, setFlipped] = useState(false);
    const [mode, setMode] = useWidgetState<"cards" | "quiz">("FlashcardsWidget.mode", cards.some((c) => c.choices?.length) ? "quiz" : "cards");
    const [picked, setPicked] = useState<number | null>(null);
    const [correctSet, setCorrectSet] = useWidgetState<number[]>("FlashcardsWidget.correctSet", [], deck);
    const [missedSet, setMissedSet] = useWidgetState<number[]>("FlashcardsWidget.missedSet", [], deck);
    const [reviewMissedOnly, setReviewMissedOnly] = useState(false);

    const activeIndices = reviewMissedOnly && missedSet.length > 0 ? missedSet : cards.map((_, i) => i);
    const safePos = Math.min(idx, Math.max(0, activeIndices.length - 1));
    const cardIdx = activeIndices[safePos] ?? 0;
    const card = cards[cardIdx] ?? cards[0];

    useEffect(() => {
      emitWidgetBus(channel, {
        kind: "study_quiz",
        title: props.title,
        total: cards.length,
        correct: correctSet.length,
        missed: missedSet.length,
        missedTopics: missedSet.map((i) => cards[i]?.front).filter(Boolean),
      });
    }, [correctSet.length, missedSet.length, cards.length, channel, props.title, cards, missedSet]);

    const go = (delta: number) => {
      setFlipped(false);
      setPicked(null);
      setIdx((p) => (p + delta + activeIndices.length) % activeIndices.length);
    };

    const answerChoice = (choiceIdx: number) => {
      if (picked !== null) return;
      setPicked(choiceIdx);
      const isRight = choiceIdx === (card.answerIndex ?? 0);
      if (isRight) {
        setCorrectSet((s) => (s.includes(cardIdx) ? s : [...s, cardIdx]));
        setMissedSet((s) => s.filter((x) => x !== cardIdx));
      } else {
        setCorrectSet(s => s.filter(i => i !== cardIdx));
        setMissedSet((s) => (s.includes(cardIdx) ? s : [...s, cardIdx]));
      }
    };

    const pct = Math.round((correctSet.length / cards.length) * 100);

    return (
      <div className="aw-root" style={{ padding: "14px 16px", gap: 10 }}>
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <span className="aw-label">{props.title}</span>
            <span className="aw-muted-mono island-num">
              {safePos + 1}/{activeIndices.length} · {pct}%
            </span>
          </div>
          <div className="aw-row-gap">
            {card.choices && card.choices.length > 0 && (
              <button
                type="button"
                className={`bar-icon-btn ${mode === "quiz" ? "is-active" : ""}`}
                style={{ width: "auto", padding: "0 8px", fontSize: 11 }}
                onClick={() => {
                  setMode((m) => (m === "quiz" ? "cards" : "quiz"));
                  setFlipped(false);
                  setPicked(null);
                }}
              >
                {mode === "quiz" ? "Cards" : "Quiz"}
              </button>
            )}
            {missedSet.length > 0 && (
              <button
                type="button"
                className={`bar-icon-btn ${reviewMissedOnly ? "is-active" : ""}`}
                style={{ width: "auto", padding: "0 8px", fontSize: 11, color: "#fbbf24" }}
                onClick={() => {
                  setReviewMissedOnly((r) => !r);
                  setIdx(0);
                  setPicked(null);
                  setFlipped(false);
                }}
              >
                Review ({missedSet.length})
              </button>
            )}
          </div>
        </div>

        {/* Progress track */}
        <div style={{ height: 4, borderRadius: 99, background: "rgba(255,255,255,0.12)", overflow: "hidden" }}>
          <div
            style={{
              height: "100%",
              width: `${pct}%`,
              background: "linear-gradient(90deg, #38bdf8, #34d399)",
              transition: "width 240ms ease",
            }}
          />
        </div>

        {mode === "cards" || !card.choices || card.choices.length === 0 ? (
          <div
            role="button"
            tabIndex={0}
            aria-label="Flip flashcard"
            onClick={() => setFlipped((f) => !f)}
            onKeyDown={(e) => {
              if (e.key === " " || e.key === "Enter") {
                e.preventDefault();
                setFlipped((f) => !f);
              }
            }}
            style={{
              perspective: 900,
              cursor: "pointer",
              minHeight: 132,
            }}
          >
            <div
              style={{
                position: "relative",
                minHeight: 132,
                transformStyle: "preserve-3d",
                transition: "transform 420ms cubic-bezier(0.22, 1.1, 0.36, 1)",
                transform: flipped ? "rotateY(180deg)" : "rotateY(0deg)",
              }}
            >
              <div
                style={{
                  position: "absolute",
                  inset: 0,
                  backfaceVisibility: "hidden",
                  borderRadius: 16,
                  padding: "16px 18px",
                  background: "rgba(255,255,255,0.07)",
                  border: "1px solid rgba(255,255,255,0.14)",
                  display: "flex",
                  flexDirection: "column",
                  justifyContent: "space-between",
                }}
              >
                <div style={{ fontSize: 10.5, opacity: 0.55, textTransform: "uppercase", letterSpacing: "0.08em" }}>
                  Prompt · Tap to flip
                </div>
                <div style={{ fontSize: 15, fontWeight: 600, lineHeight: 1.4 }}>{card.front}</div>
                <div style={{ display: "flex", justifyContent: "flex-end", opacity: 0.5 }}>
                  <RotateCw className="size-3.5" />
                </div>
              </div>

              <div
                style={{
                  position: "absolute",
                  inset: 0,
                  backfaceVisibility: "hidden",
                  transform: "rotateY(180deg)",
                  borderRadius: 16,
                  padding: "16px 18px",
                  background: "rgba(52,211,153,0.12)",
                  border: "1px solid rgba(52,211,153,0.32)",
                  display: "flex",
                  flexDirection: "column",
                  justifyContent: "space-between",
                }}
              >
                <div style={{ fontSize: 10.5, color: "#34d399", textTransform: "uppercase", letterSpacing: "0.08em" }}>
                  Answer
                </div>
                <div style={{ fontSize: 14, lineHeight: 1.45 }}>{card.back}</div>
                <div style={{ display: "flex", gap: 8, justifyContent: "flex-end" }} onClick={(e) => e.stopPropagation()}>
                  <button
                    type="button"
                    className="bar-icon-btn"
                    style={{ width: "auto", padding: "0 10px", fontSize: 11, color: "#fb7185" }}
                    onClick={() => {
                      setCorrectSet(s => s.filter(i => i !== cardIdx));
                      setMissedSet((s) => (s.includes(cardIdx) ? s : [...s, cardIdx]));
                      go(1);
                    }}
                  >
                    Review
                  </button>
                  <button
                    type="button"
                    className="bar-icon-btn"
                    style={{ width: "auto", padding: "0 10px", fontSize: 11, color: "#34d399" }}
                    onClick={() => {
                      setCorrectSet((s) => (s.includes(cardIdx) ? s : [...s, cardIdx]));
                      setMissedSet((s) => s.filter((x) => x !== cardIdx));
                      go(1);
                    }}
                  >
                    Got it ✓
                  </button>
                </div>
              </div>
            </div>
          </div>
        ) : (
          <div style={{ display: "flex", flexDirection: "column", gap: 7 }}>
            <div style={{ fontSize: 14, fontWeight: 600, lineHeight: 1.35, marginBottom: 2 }}>{card.front}</div>
            {card.choices.map((ch, ci) => {
              const isAnswer = ci === (card.answerIndex ?? 0);
              const isSelected = picked === ci;
              let bg = "rgba(255,255,255,0.07)";
              let border = "1px solid rgba(255,255,255,0.14)";
              if (picked !== null) {
                if (isAnswer) {
                  bg = "rgba(52,211,153,0.18)";
                  border = "1px solid rgba(52,211,153,0.5)";
                } else if (isSelected) {
                  bg = "rgba(251,113,133,0.18)";
                  border = "1px solid rgba(251,113,133,0.5)";
                }
              }
              return (
                <button
                  key={ci}
                  type="button"
                  onClick={() => answerChoice(ci)}
                  style={{
                    textAlign: "left",
                    padding: "8px 11px",
                    borderRadius: 11,
                    background: bg,
                    border,
                    color: "inherit",
                    fontSize: 12.5,
                    cursor: "pointer",
                    display: "flex",
                    alignItems: "center",
                    justifyContent: "space-between",
                    gap: 8,
                  }}
                >
                  <span>{ch}</span>
                  {picked !== null && isAnswer && <CheckCircle2 className="size-3.5 text-emerald-400 shrink-0" />}
                  {picked !== null && isSelected && !isAnswer && <XCircle className="size-3.5 text-rose-400 shrink-0" />}
                </button>
              );
            })}
            {picked !== null && (
              <div style={{ fontSize: 11.5, opacity: 0.78, paddingTop: 2, display: "flex", alignItems: "center", gap: 6 }}>
                <Sparkles className="size-3 text-sky-400 shrink-0" />
                <span>{card.back}</span>
              </div>
            )}
          </div>
        )}

        <div className="aw-row-between">
          <button type="button" className="bar-icon-btn" aria-label="Previous card" onClick={() => go(-1)}>
            <ChevronLeft className="size-4" />
          </button>
          <span className="aw-muted-mono island-num">
            {correctSet.length} mastered · {missedSet.length} review
          </span>
          <button type="button" className="bar-icon-btn" aria-label="Next card" onClick={() => go(1)}>
            <ChevronRight className="size-4" />
          </button>
        </div>
      </div>
    );
  },
});
