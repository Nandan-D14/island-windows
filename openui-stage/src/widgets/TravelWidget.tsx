import { useWidgetState } from "../widgetState";
import React, { useMemo, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { Plus, Minus, Plane } from "lucide-react";
import { RangeSlider } from "@/components/liquid-glass/controls/RangeSlider";

const CAT_COLORS = ["#38bdf8", "#34d399", "#fbbf24", "#fb7185"];

export const LiquidTravelWidget = defineComponent({
  name: "LiquidTravelWidget",
  description:
    "Interactive Travel Planner with adjustable trip duration, travelers count, editable day-by-day itinerary, interactive category budget sliders, category breakdown bar, and live per-person calculations.",
  props: z.object({
    destination: z.string(),
    days: z.number().optional(),
    travelers: z.number().optional(),
    currency: z.string().optional(),
    itinerary: z.array(z.object({ day: z.number(), title: z.string(), notes: z.string().optional() })).optional(),
    budget: z
      .object({
        stay: z.number().optional(),
        food: z.number().optional(),
        transport: z.number().optional(),
        activities: z.number().optional(),
      })
      .optional(),
  }),
  component: ({ props }) => {
    const cur = props.currency || "$";
    const [days, setDays] = useWidgetState("TravelWidget.days", () => Math.max(1, Math.min(21, Math.round(props.days ?? 5))));
    const [travelers, setTravelers] = useWidgetState("TravelWidget.travelers", () => Math.max(1, Math.min(12, Math.round(props.travelers ?? 2))));
    const [stayPerNight, setStayPerNight] = useWidgetState("TravelWidget.stayPerNight", () => props.budget?.stay ?? 140);
    const [foodPerDay, setFoodPerDay] = useWidgetState("TravelWidget.foodPerDay", () => props.budget?.food ?? 55);
    const [transportTotal, setTransportTotal] = useWidgetState("TravelWidget.transportTotal", () => props.budget?.transport ?? 280);
    const [activitiesPerDay, setActivitiesPerDay] = useWidgetState("TravelWidget.activitiesPerDay", () => props.budget?.activities ?? 40);

    const [itinerary, setItinerary] = useWidgetState("TravelWidget.itinerary", () =>
      props.itinerary && props.itinerary.length > 0
        ? props.itinerary
        : Array.from({ length: Math.max(1, props.days ?? 5) }, (_, i) => ({
            day: i + 1,
            title: i === 0 ? "Arrival & Check-in" : i === (props.days ?? 5) - 1 ? "Departure" : `Explore Day ${i + 1}`,
            notes: "",
          }))
    );

    const visibleItinerary = useMemo(() => {
      if (itinerary.length >= days) return itinerary.slice(0, days);
      const extra = Array.from({ length: days - itinerary.length }, (_, i) => ({
        day: itinerary.length + i + 1,
        title: `Day ${itinerary.length + i + 1} Plan`,
        notes: "",
      }));
      return [...itinerary, ...extra];
    }, [itinerary, days]);

    const totals = useMemo(() => {
      const stay = stayPerNight * Math.max(1, days - 1);
      const food = foodPerDay * days * travelers;
      const transport = transportTotal * travelers;
      const activities = activitiesPerDay * days * travelers;
      const total = stay + food + transport + activities;
      return {
        stay,
        food,
        transport,
        activities,
        total,
        perPerson: total / travelers,
      };
    }, [stayPerNight, foodPerDay, transportTotal, activitiesPerDay, days, travelers]);

    const cats = [
      { name: "Stay", val: totals.stay, color: CAT_COLORS[0] },
      { name: "Food", val: totals.food, color: CAT_COLORS[1] },
      { name: "Transport", val: totals.transport, color: CAT_COLORS[2] },
      { name: "Activities", val: totals.activities, color: CAT_COLORS[3] },
    ];

    return (
      <div className="aw-root" style={{ padding: "12px 14px", gap: 10 }}>
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <Plane className="size-3.5 text-sky-400" />
            <span className="aw-label">{props.destination}</span>
          </div>
          <div className="aw-row-gap" style={{ fontSize: 11.5 }}>
            <button type="button" className="bar-icon-btn" aria-label="Fewer days" onClick={() => setDays((d) => Math.max(1, d - 1))}>
              <Minus className="size-3" />
            </button>
            <span className="island-num font-semibold">{days}d</span>
            <button type="button" className="bar-icon-btn" aria-label="More days" onClick={() => setDays((d) => Math.min(21, d + 1))}>
              <Plus className="size-3" />
            </button>
            <span style={{ opacity: 0.4 }}>·</span>
            <button type="button" className="bar-icon-btn" aria-label="Fewer travelers" onClick={() => setTravelers((t) => Math.max(1, t - 1))}>
              <Minus className="size-3" />
            </button>
            <span className="island-num font-semibold">{travelers}p</span>
            <button type="button" className="bar-icon-btn" aria-label="More travelers" onClick={() => setTravelers((t) => Math.min(12, t + 1))}>
              <Plus className="size-3" />
            </button>
          </div>
        </div>

        {/* Hero Totals */}
        <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: 8 }}>
          <div style={{ padding: "8px 10px", borderRadius: 12, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.1)" }}>
            <div style={{ fontSize: 10, opacity: 0.6 }}>Trip Total</div>
            <div className="island-num" style={{ fontSize: 20, fontWeight: 600 }}>{cur}{Math.round(totals.total).toLocaleString()}</div>
          </div>
          <div style={{ padding: "8px 10px", borderRadius: 12, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.1)" }}>
            <div style={{ fontSize: 10, opacity: 0.6 }}>Per Person</div>
            <div className="island-num" style={{ fontSize: 20, fontWeight: 600, color: "#34d399" }}>{cur}{Math.round(totals.perPerson).toLocaleString()}</div>
          </div>
        </div>

        {/* Category stacked bar */}
        <div style={{ display: "flex", height: 7, borderRadius: 99, overflow: "hidden", background: "rgba(255,255,255,0.08)" }}>
          {cats.map((c) => (
            <div
              key={c.name}
              title={`${c.name}: ${cur}${Math.round(c.val).toLocaleString()}`}
              style={{ width: `${(c.val / Math.max(1, totals.total)) * 100}%`, background: c.color }}
            />
          ))}
        </div>

        {/* Budget sliders */}
        <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: 8 }}>
          <RangeSlider label={`Stay/night (${cur})`} value={stayPerNight} min={30} max={600} step={10} size="sm" color="#38bdf8" onChange={setStayPerNight} />
          <RangeSlider label={`Food/day (${cur})`} value={foodPerDay} min={15} max={250} step={5} size="sm" color="#34d399" onChange={setFoodPerDay} />
          <RangeSlider label={`Transit (${cur})`} value={transportTotal} min={20} max={1500} step={20} size="sm" color="#fbbf24" onChange={setTransportTotal} />
          <RangeSlider label={`Activities/day (${cur})`} value={activitiesPerDay} min={0} max={250} step={5} size="sm" color="#fb7185" onChange={setActivitiesPerDay} />
        </div>

        {/* Editable Itinerary */}
        <div style={{ maxHeight: 136, overflowY: "auto", display: "flex", flexDirection: "column", gap: 5 }}>
          {visibleItinerary.map((item, i) => (
            <div key={item.day} style={{ display: "flex", alignItems: "center", gap: 8, fontSize: 11.5 }}>
              <span className="island-num" style={{ opacity: 0.55, width: 38, flexShrink: 0 }}>Day {item.day}</span>
              <input
                aria-label={`Day ${item.day} plan`}
                value={item.title}
                onChange={(e) => {
                  const val = e.target.value;
                  setItinerary((prev) => {
                    const copy = [...prev];
                    if (copy[i]) copy[i] = { ...copy[i], title: val };
                    else copy.push({ day: item.day, title: val, notes: "" });
                    return copy;
                  });
                }}
                style={{
                  flex: 1,
                  background: "rgba(255,255,255,0.05)",
                  border: "1px solid rgba(255,255,255,0.1)",
                  borderRadius: 8,
                  padding: "4px 8px",
                  color: "inherit",
                  fontSize: 11.5,
                }}
              />
            </div>
          ))}
        </div>
      </div>
    );
  },
});
