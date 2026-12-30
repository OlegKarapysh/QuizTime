/**
 * The data `tools/build-app-data` writes from the bank's YAML.
 * `tools/QuizBank/App/AppData.cs` declares the same shape; change them together.
 */
export interface Roadmap {
  id: string;
  title: string;
  /** In display order. */
  nodes: RoadmapNode[];
}

export interface RoadmapNode {
  id: string;
  title: string;
  /** Missing for top-level nodes. */
  parent?: string;
  questions: Question[];
}

export interface Question {
  id: string;
  concept: string;
  area: string;
  level: 'beginner' | 'intermediate' | 'advanced';
  type: 'single-choice' | 'multi-choice' | 'ordering';
  targets: Targets;
  stem: string;
  code?: { lang: string; text: string };
  options: Option[];
  /** Option ids: one for single-choice, the correct ones for multi-choice, all of them in order for ordering. */
  answer: string[];
  explanation: { takeaway: string; details: string };
  sources: Source[];
}

/** The versions the marked answer holds for. */
export interface Targets {
  dotnet?: string;
  efcore?: string;
  npgsql?: string;
  postgres?: string;
  /** Libraries, products and services. One without versions, such as Amazon S3, has only a name. */
  tools?: { name: string; version?: string }[];
}

export interface Option {
  id: string;
  text: string;
}

export interface Source {
  kind: 'proof' | 'further';
  title: string;
  url: string;
  lookFor: string;
}

/** The nodes directly under a node, or the top-level nodes. */
export function childrenOf(roadmap: Roadmap, parent?: string): RoadmapNode[] {
  return roadmap.nodes.filter((node) => node.parent === parent);
}
