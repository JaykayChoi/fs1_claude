using System.Collections.Generic;
using UnityEngine;
using VContainer;
using VContainer.Unity;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Homestead/QV ambient object spawner. Drops trees, rocks and grass onto
    /// passable cells inside playableArea, enforcing a minimum 1-cell gap
    /// between trees. Does NOT block passability — objects are visual decoration
    /// only; blocking is reserved for facilities placed by FacilitySpawner.
    /// All cell <-> world transforms go through IGridCoordinateService.
    /// </summary>
    public sealed class ObjectSpawner : MonoBehaviour
    {
        [SerializeField] private Transform objectRoot;
        [SerializeField] private GameObject treePrefab;
        [SerializeField] private GameObject rockPrefab;
        [SerializeField] private GameObject grassPrefab;

        [Tooltip("Cell-space rectangle inside which ambient objects spawn.")]
        [SerializeField] private BoundsInt playableArea = new BoundsInt(-20, -20, 0, 40, 40, 1);

        [SerializeField, Range(0f, 0.5f)] private float treeDensity = 0.06f;
        [SerializeField, Range(0f, 0.5f)] private float rockDensity = 0.03f;
        [SerializeField, Range(0f, 0.5f)] private float grassDensity = 0.10f;

        [SerializeField] private int randomSeed;

        private IGridCoordinateService grid;
        private PassabilityManager passability;
        private IObjectResolver resolver;

        [Inject]
        public void Construct(
            IGridCoordinateService grid,
            PassabilityManager passability,
            IObjectResolver resolver)
        {
            this.grid = grid;
            this.passability = passability;
            this.resolver = resolver;
        }

        public void SpawnAll()
        {
            System.Random rng = randomSeed != 0
                ? new System.Random(randomSeed)
                : new System.Random();

            HashSet<Vector3Int> trees = new HashSet<Vector3Int>();
            HashSet<Vector3Int> occupied = new HashSet<Vector3Int>();

            // Pass 1: trees with adjacency-1 spacing.
            if (treePrefab != null && treeDensity > 0f)
            {
                foreach (Vector3Int cell in grid.EnumerateCells(playableArea))
                {
                    if (occupied.Contains(cell))
                    {
                        continue;
                    }
                    if (passability != null && !passability.IsPassable(cell))
                    {
                        continue;
                    }
                    if (rng.NextDouble() > treeDensity)
                    {
                        continue;
                    }
                    if (HasAdjacentTree(trees, cell))
                    {
                        continue;
                    }

                    SpawnPrefab(treePrefab, cell);
                    trees.Add(cell);
                    occupied.Add(cell);
                }
            }

            // Pass 2: rocks (no adjacency rule; just don't overlap occupied).
            if (rockPrefab != null && rockDensity > 0f)
            {
                foreach (Vector3Int cell in grid.EnumerateCells(playableArea))
                {
                    if (occupied.Contains(cell))
                    {
                        continue;
                    }
                    if (passability != null && !passability.IsPassable(cell))
                    {
                        continue;
                    }
                    if (rng.NextDouble() > rockDensity)
                    {
                        continue;
                    }

                    SpawnPrefab(rockPrefab, cell);
                    occupied.Add(cell);
                }
            }

            // Pass 3: grass (decorative, no passability block).
            if (grassPrefab != null && grassDensity > 0f)
            {
                foreach (Vector3Int cell in grid.EnumerateCells(playableArea))
                {
                    if (occupied.Contains(cell))
                    {
                        continue;
                    }
                    if (passability != null && !passability.IsPassable(cell))
                    {
                        continue;
                    }
                    if (rng.NextDouble() > grassDensity)
                    {
                        continue;
                    }

                    SpawnPrefab(grassPrefab, cell);
                }
            }
        }

        private static bool HasAdjacentTree(HashSet<Vector3Int> trees, Vector3Int cell)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0)
                    {
                        continue;
                    }
                    Vector3Int neighbor = new Vector3Int(cell.x + dx, cell.y + dy, cell.z);
                    if (trees.Contains(neighbor))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private GameObject SpawnPrefab(GameObject prefab, Vector3Int cell)
        {
            Transform parent = objectRoot != null ? objectRoot : transform;
            GameObject go = resolver != null
                ? resolver.Instantiate(prefab, parent)
                : Instantiate(prefab, parent);
            go.transform.position = grid.CellToCenterWorld(cell);

            SpriteRenderer sr = go.GetComponentInChildren<SpriteRenderer>();
            if (sr != null)
            {
                sr.sortingLayerName = SortingLayerUtil.GameplayYSort;
                sr.spriteSortPoint = SpriteSortPoint.Pivot;
            }
            return go;
        }
    }
}
