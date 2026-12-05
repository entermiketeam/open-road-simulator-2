// Package structure reads and checks soft-body structure files (schema crashsim.structure/1).
package structure

import (
	"encoding/json"
	"fmt"
	"math"
	"os"
	"sort"
)

const Schema = "crashsim.structure/1"

type Node struct {
	ID       string     `json:"id"`
	Pos      [3]float64 `json:"pos"`
	Mass     float64    `json:"mass"`
	Part     string     `json:"part"`
	Friction float64    `json:"friction"`
}

// Beam limits are pointers because null means "never" (infinity).
type Beam struct {
	A, B       string
	K          float64  `json:"k"`
	C          float64  `json:"c"`
	YieldT     *float64 `json:"yieldT"`
	YieldC     *float64 `json:"yieldC"`
	BreakT     *float64 `json:"breakT"`
	BreakC     *float64 `json:"breakC"`
	BreakForce *float64 `json:"breakForce"`
	Kind       string   `json:"kind"`
}

type File struct {
	Schema             string      `json:"schema"`
	Name               string      `json:"name"`
	CollisionThickness float64     `json:"collisionThickness"`
	Nodes              []Node      `json:"nodes"`
	Beams              []Beam      `json:"beams"`
	Triangles          [][3]string `json:"triangles"`
}

func Load(path string) (*File, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, err
	}
	var f File
	if err := json.Unmarshal(data, &f); err != nil {
		return nil, fmt.Errorf("%s: %w", path, err)
	}
	if f.Schema != Schema {
		return nil, fmt.Errorf("%s: schema %q, want %q", path, f.Schema, Schema)
	}
	return &f, nil
}

type PartStats struct {
	Name        string
	Nodes       int
	Mass        float64
	Beams       int // fully inside the part
	Attachments int // beams to other parts
}

type Report struct {
	Name               string
	Nodes, Beams, Tris int
	Mass               float64
	Min, Max           [3]float64
	CenterOfMass       [3]float64
	Parts              []PartStats
	Components         int     // connected groups of nodes; more than 1 means loose pieces
	WorstRatio         float64 // stability measure at the given rate, must stay below 1
	WorstNode          string
	UnstableNodes      int
	Errors, Warnings   []string
}

// Check validates the structure and measures it. hz is the solver rate the structure must survive.
func Check(f *File, hz float64) *Report {
	r := &Report{Name: f.Name, Nodes: len(f.Nodes), Beams: len(f.Beams), Tris: len(f.Triangles)}
	errf := func(format string, a ...any) { r.Errors = append(r.Errors, fmt.Sprintf(format, a...)) }
	warnf := func(format string, a ...any) { r.Warnings = append(r.Warnings, fmt.Sprintf(format, a...)) }

	index := make(map[string]int, len(f.Nodes))
	parts := map[string]*PartStats{}
	for i := range r.Min {
		r.Min[i], r.Max[i] = math.Inf(1), math.Inf(-1)
	}
	for i, n := range f.Nodes {
		if _, dup := index[n.ID]; dup {
			errf("duplicate node id %q", n.ID)
		}
		index[n.ID] = i
		if !(n.Mass > 0) || math.IsInf(n.Mass, 0) {
			errf("node %q: mass %v must be positive", n.ID, n.Mass)
			continue
		}
		p := parts[n.Part]
		if p == nil {
			p = &PartStats{Name: n.Part}
			parts[n.Part] = p
		}
		p.Nodes++
		p.Mass += n.Mass
		r.Mass += n.Mass
		for a := 0; a < 3; a++ {
			r.Min[a] = math.Min(r.Min[a], n.Pos[a])
			r.Max[a] = math.Max(r.Max[a], n.Pos[a])
			r.CenterOfMass[a] += n.Pos[a] * n.Mass
		}
	}
	if r.Mass > 0 {
		for a := 0; a < 3; a++ {
			r.CenterOfMass[a] /= r.Mass
		}
	}

	sumK := make([]float64, len(f.Nodes))
	sumC := make([]float64, len(f.Nodes))
	degree := make([]int, len(f.Nodes))
	parent := make([]int, len(f.Nodes))
	for i := range parent {
		parent[i] = i
	}
	var find func(int) int
	find = func(i int) int {
		for parent[i] != i {
			parent[i] = parent[parent[i]]
			i = parent[i]
		}
		return i
	}
	seen := map[[2]int]bool{}
	for i, b := range f.Beams {
		ia, okA := index[b.A]
		ib, okB := index[b.B]
		if !okA || !okB {
			errf("beam %d: unknown node %q-%q", i, b.A, b.B)
			continue
		}
		if ia == ib {
			errf("beam %d: both ends are node %q", i, b.A)
			continue
		}
		key := [2]int{min(ia, ib), max(ia, ib)}
		if seen[key] {
			warnf("duplicate beam %s-%s", b.A, b.B)
		}
		seen[key] = true
		if !(b.K > 0) {
			errf("beam %s-%s: stiffness %v must be positive", b.A, b.B, b.K)
		}
		if b.C < 0 {
			errf("beam %s-%s: negative damping", b.A, b.B)
		}
		d := 0.0
		for a := 0; a < 3; a++ {
			d += (f.Nodes[ia].Pos[a] - f.Nodes[ib].Pos[a]) * (f.Nodes[ia].Pos[a] - f.Nodes[ib].Pos[a])
		}
		if d < 1e-10 {
			errf("beam %s-%s: zero length", b.A, b.B)
		}
		sumK[ia] += b.K
		sumK[ib] += b.K
		sumC[ia] += b.C
		sumC[ib] += b.C
		degree[ia]++
		degree[ib]++
		parent[find(ia)] = find(ib)
		if pa, pb := f.Nodes[ia].Part, f.Nodes[ib].Part; pa == pb {
			parts[pa].Beams++
		} else {
			parts[pa].Attachments++
			parts[pb].Attachments++
		}
	}

	dt := 1 / hz
	roots := map[int]bool{}
	for i, n := range f.Nodes {
		roots[find(i)] = true
		if degree[i] == 0 {
			errf("node %q has no beams", n.ID)
		} else if degree[i] < 3 {
			warnf("node %q has only %d beam(s): it can swing freely", n.ID, degree[i])
		}
		if n.Mass > 0 {
			ratio := dt*dt*sumK[i]/n.Mass + dt*sumC[i]/n.Mass
			if ratio > r.WorstRatio {
				r.WorstRatio, r.WorstNode = ratio, n.ID
			}
			if ratio >= 1 {
				r.UnstableNodes++
			}
		}
	}
	r.Components = len(roots)
	if r.UnstableNodes > 0 {
		errf("%d node(s) exceed the stability limit at %.0f Hz (worst %.2f at %q): lower stiffness, add mass or raise the solver rate",
			r.UnstableNodes, hz, r.WorstRatio, r.WorstNode)
	}
	if r.Components > 1 {
		warnf("structure consists of %d unconnected pieces", r.Components)
	}
	for i, t := range f.Triangles {
		for _, id := range t {
			if _, ok := index[id]; !ok {
				errf("triangle %d: unknown node %q", i, id)
			}
		}
		if t[0] == t[1] || t[1] == t[2] || t[0] == t[2] {
			errf("triangle %d: repeated node", i)
		}
	}
	for name, p := range parts {
		if p.Attachments == 0 && len(parts) > 1 {
			warnf("part %q is not attached to any other part", name)
		}
		r.Parts = append(r.Parts, *p)
	}
	sort.Slice(r.Parts, func(i, j int) bool { return r.Parts[i].Mass > r.Parts[j].Mass })
	return r
}
