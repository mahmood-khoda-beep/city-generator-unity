# City Generator for Unity

A Unity editor port of the Blender Terrain City Generator.

## Install
Unzip and drag the `CityGenerator` folder into your project's `Assets` folder.
Open it with **Tools > City Generator**. Written for Unity 2021.3 and newer.

## Try it
In an empty scene, click **Create Demo Scene**, then **Generate Cities**.

## Your own scene
1. Click **Set Up City Generator In This Scene**.
2. Set **Terrain** to a Unity Terrain or a mesh object.
3. Add building prefabs to **Buildings**. Their front should face **+Z**.
4. Move the Scene view over the terrain and click **Add City**. Drag the circle to
   resize it; rotate it around Y to turn its street grid.
5. Click **Generate Cities**.

**Add Road** creates a hand drawn road: select it and drag its points.

## Trees
Under **Procedural Trees**, each layer has a prefab, a density, and range sliders for
**Height** (0 = lowest ground, 1 = highest) and **Slope** (degrees). Click
**Apply Trees Only**, or leave **Apply On Generate** ticked. On a Unity Terrain the
prefab needs a MeshRenderer or LODGroup on its root. Trees you paint yourself are kept.

## Noise preview
Expand a layer's **Noise Mask** and tick **Enabled** to see it in black and white over the
terrain, seen from above. White is where the layer appears in full.

## How it behaves
- **Unity Terrain:** the city is cut into your terrain itself, so you can sculpt it
  with the brushes at any time. Click **Generate Cities** again (or use Auto Update)
  and roads and buildings adapt. Ground under roads and junctions is flattened again.
  **Clear** removes the city and its cut and fill, and keeps your sculpting.
- Keep `Assets/CityGenGenerated`: it records the ground without the city.
- **Mesh terrain:** a graded copy is made and your mesh is disabled. Edit the original.
- Changes you make inside `CityGen Output` are lost on the next generate.
- **Max Grade** is a target; steep ground between cities can exceed it.

## Differences from the Blender add-on
| Blender | Unity |
|---|---|
| Sphere empties | `CityMarker` objects |
| Curve objects | `RoadPath` objects |
| Building collection | List of prefabs |
| Front is -Y | Front is +Z |
| Profile curves | Lists of points (empty = automatic) |

The same seed gives a different building layout from Blender.
