// Package telemetry reads crash-test recordings (JSON lines, schema crashsim.telemetry/1) and measures them.
package telemetry

import (
	"bufio"
	"encoding/json"
	"fmt"
	"math"
	"os"
)

type BodyInfo struct {
	Name  string  `json:"name"`
	Mass  float64 `json:"mass"`
	Nodes int     `json:"nodes"`
	Beams int     `json:"beams"`
}

type Part struct {
	Body              int     `json:"body"`
	Name              string  `json:"name"`
	Detached          bool    `json:"detached"`
	Attachments       int     `json:"attachments"`
	AttachmentsBroken int     `json:"attachmentsBroken"`
	Beams             int     `json:"beams"`
	BeamsBroken       int     `json:"beamsBroken"`
	PlasticJ          float64 `json:"plasticJ"`
}

type record struct {
	Type          string     `json:"type"`
	Schema        string     `json:"schema"`
	Test          string     `json:"test"`
	SolverHz      int        `json:"solverHz"`
	Speed         float64    `json:"speed"`
	AngleDeg      float64    `json:"angleDeg"`
	Bodies        []BodyInfo `json:"bodies"`
	T             float64    `json:"t"`
	Body          int        `json:"body"`
	Pos           [3]float64 `json:"pos"`
	Vel           [3]float64 `json:"vel"`
	Size          [3]float64 `json:"size"`
	KE            float64    `json:"ke"`
	Broken        int        `json:"broken"`
	ObstacleForce float64    `json:"obstacleForce"`
	BodyForce     float64    `json:"bodyForce"`
	Plastic       float64    `json:"plastic"`
	Damping       float64    `json:"damping"`
	Contact       float64    `json:"contact"`
	Rupture       float64    `json:"rupture"`
	External      float64    `json:"external"`
	StartEnergy   float64    `json:"startEnergy"`
	EndEnergy     float64    `json:"endEnergy"`
	Parts         []Part     `json:"parts"`
}

type Frame struct {
	T        float64
	Pos, Vel [3]float64
	Size     [3]float64
	KE       float64
	Broken   int
}

// BodyResult is what one soft body went through during the run.
type BodyResult struct {
	BodyInfo
	Frames       []Frame
	StartSpeed   float64    // m/s
	EndSpeed     float64    // m/s
	DeltaV       float64    // largest change of velocity, m/s
	PeakDecelG   float64    // 10 ms moving average
	PeakDecelAt  float64    // s
	SizeChange   [3]float64 // bounding box, end minus start, m
	BrokenBeams  int
	Displacement float64 // m
}

type Run struct {
	Path                               string
	Test                               string
	SolverHz                           int
	Speed, AngleDeg                    float64
	Duration                           float64
	Bodies                             []BodyResult
	PeakObstacleForce, PeakBodyForce   float64 // N
	PeakForceAt                        float64 // s
	Plastic, Damping, Contact, Rupture float64 // J
	StartEnergy, EndEnergy             float64 // J
	External                           float64 // J, work put in by moving obstacles (press plates)
	HasSummary                         bool
	Parts                              []Part
	Breaks                             int
}

// EnergyError is the share of the starting energy the bookkeeping cannot account for.
func (r *Run) EnergyError() float64 {
	if !r.HasSummary || r.StartEnergy == 0 {
		return math.NaN()
	}
	return math.Abs(r.EndEnergy+r.Plastic+r.Damping+r.Contact+r.Rupture-r.External-r.StartEnergy) / math.Abs(r.StartEnergy+r.External)
}

func norm(v [3]float64) float64 { return math.Sqrt(v[0]*v[0] + v[1]*v[1] + v[2]*v[2]) }

func Load(path string) (*Run, error) {
	file, err := os.Open(path)
	if err != nil {
		return nil, err
	}
	defer file.Close()

	run := &Run{Path: path}
	sc := bufio.NewScanner(file)
	sc.Buffer(make([]byte, 1<<20), 1<<26)
	line := 0
	for sc.Scan() {
		line++
		var rec record
		if err := json.Unmarshal(sc.Bytes(), &rec); err != nil {
			return nil, fmt.Errorf("%s:%d: %w", path, line, err)
		}
		switch rec.Type {
		case "header":
			if rec.Schema != "crashsim.telemetry/1" {
				return nil, fmt.Errorf("%s: schema %q is not supported", path, rec.Schema)
			}
			run.Test, run.SolverHz, run.Speed, run.AngleDeg = rec.Test, rec.SolverHz, rec.Speed, rec.AngleDeg
			for _, b := range rec.Bodies {
				run.Bodies = append(run.Bodies, BodyResult{BodyInfo: b})
			}
		case "frame":
			if rec.Body < 0 || rec.Body >= len(run.Bodies) {
				return nil, fmt.Errorf("%s:%d: frame for unknown body %d", path, line, rec.Body)
			}
			b := &run.Bodies[rec.Body]
			b.Frames = append(b.Frames, Frame{T: rec.T, Pos: rec.Pos, Vel: rec.Vel, Size: rec.Size, KE: rec.KE, Broken: rec.Broken})
			if rec.ObstacleForce > run.PeakObstacleForce {
				run.PeakObstacleForce, run.PeakForceAt = rec.ObstacleForce, rec.T
			}
			if rec.BodyForce > run.PeakBodyForce {
				run.PeakBodyForce = rec.BodyForce
				if run.PeakObstacleForce == 0 {
					run.PeakForceAt = rec.T
				}
			}
			run.Plastic, run.Damping, run.Contact, run.Rupture = rec.Plastic, rec.Damping, rec.Contact, rec.Rupture
			run.Duration = rec.T
		case "break":
			run.Breaks++
		case "summary":
			run.HasSummary = true
			run.StartEnergy, run.EndEnergy = rec.StartEnergy, rec.EndEnergy
			run.Plastic, run.Damping, run.Contact, run.Rupture = rec.Plastic, rec.Damping, rec.Contact, rec.Rupture
			run.External = rec.External
			run.Parts = rec.Parts
		}
	}
	if err := sc.Err(); err != nil {
		return nil, err
	}
	if len(run.Bodies) == 0 {
		return nil, fmt.Errorf("%s: no header record", path)
	}
	for i := range run.Bodies {
		measure(&run.Bodies[i])
	}
	return run, nil
}

func measure(b *BodyResult) {
	n := len(b.Frames)
	if n == 0 {
		return
	}
	first, last := b.Frames[0], b.Frames[n-1]
	b.StartSpeed, b.EndSpeed = norm(first.Vel), norm(last.Vel)
	b.BrokenBeams = last.Broken
	for a := 0; a < 3; a++ {
		b.SizeChange[a] = last.Size[a] - first.Size[a]
	}
	b.Displacement = norm([3]float64{last.Pos[0] - first.Pos[0], last.Pos[1] - first.Pos[1], last.Pos[2] - first.Pos[2]})

	const window = 10 // frames, 10 ms at the 1 kHz sample rate
	for i := 0; i < n; i++ {
		dv := norm([3]float64{b.Frames[i].Vel[0] - first.Vel[0], b.Frames[i].Vel[1] - first.Vel[1], b.Frames[i].Vel[2] - first.Vel[2]})
		b.DeltaV = math.Max(b.DeltaV, dv)
		if i < window {
			continue
		}
		p, q := b.Frames[i-window], b.Frames[i]
		if dt := q.T - p.T; dt > 0 {
			a := norm([3]float64{q.Vel[0] - p.Vel[0], q.Vel[1] - p.Vel[1], q.Vel[2] - p.Vel[2]}) / dt / 9.81
			if a > b.PeakDecelG {
				b.PeakDecelG, b.PeakDecelAt = a, q.T
			}
		}
	}
}
