"""Read local Bannerlord files and check SeaRaid.json against the C# camera trajectory.

Run Test-FilmPreset.ps1 first. Requires Python 3 and NumPy. All scene checks are static. A navmesh is not a rendered mesh.
"""
from pathlib import Path
import argparse
import hashlib
import json
import math
import struct
import xml.etree.ElementTree as ET

import numpy as np

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--game', type=Path, default=Path(
    r'F:\steam\steamapps\common\Mount & Blade II Bannerlord'))
tools = Path(__file__).resolve().parents[2]
parser.add_argument('--trajectory', type=Path, default=tools / 'Build/FilmPresetTests/synthetic-trajectory.csv')
parser.add_argument('--report',type=Path,default=tools / 'Reports/Director-v0.9.4/sturgia_castle_siege_001.static.json')
args = parser.parse_args()
preset = json.loads((tools / 'Source/Presets/SeaRaid.json').read_text(encoding='utf-8-sig'))
assert preset['WallLevel'] == 1 and preset['BrokenWall'] == 'right'
assert preset['Scene'] == 'sturgia_castle_siege_001'
trajectory = np.loadtxt(args.trajectory, delimiter=',', skiprows=1)
assert trajectory.shape == (900,9) and np.allclose(trajectory[:,0],np.arange(900)/30)
assert np.isfinite(trajectory).all()
root = args.game
scene = preset['Scene']
folder = root / 'Modules' / 'SandBox' / 'SceneObj' / scene
xml = folder / 'scene.xscene'
nav = folder / 'navmesh.bin'
flora = folder / 'flora.bin'
settlements = root / 'Modules' / 'SandBox' / 'ModuleData' / 'settlements.xml'
r = ET.parse(xml).getroot()
entities = r.find('entities')
levels = {e.get('name'):int(e.get('mask')) for e in r.find('levels')}
assert levels['level_1'] == 2 and levels['siege'] == 16
mask = levels['level_1'] | levels['siege']
defined = sum(levels.values())
settlement = ET.parse(settlements).find('.//Settlement[@id="castle_S1"]')
assert settlement.get('culture') == 'Culture.sturgia'
assert settlement.find('.//Location[@id="center"]').get('scene_name_1') == scene


def name(e):
    return e.get('prefab') or e.get('name') or ''


def position(e):
    return tuple(map(float, e.find('transform').get('position').split(',')))


def tags(e):
    return [t.get('name') for t in e.findall('tags/tag')]


def layer_tags(e):
    return [t.get('name') for t in e.findall('levels/level')]


def level_one(e):
    tagged = set(layer_tags(e))
    if tagged.intersection({'level_1','level_2','level_3'}) and 'level_1' not in tagged:
        return False
    if tagged.intersection({'civilian','siege'}) and 'siege' not in tagged:
        return False
    return True


def points_named(key):
    return [position(c) for c in entities if name(c) == key and level_one(c)]


def unpack_scene_nav(data):
    # The installed RNM1 file has a 48-byte header and one LZ4 block.
    assert data[:4] == b'RNM1'
    size, = struct.unpack_from('<Q',data,16)
    cursor = 48
    result = bytearray()

    def length(n):
        nonlocal cursor
        if n == 15:
            while True:
                inc = data[cursor]
                cursor += 1
                n += inc
                if inc != 255:
                    break
        return n

    while cursor < len(data):
        token = data[cursor]
        cursor += 1
        literals = length(token >> 4)
        result.extend(data[cursor:cursor+literals])
        cursor += literals
        if cursor == len(data):
            break
        dist, = struct.unpack_from('<H',data,cursor)
        cursor += 2
        repeats = 4 + length(token & 15)
        assert 0 < dist <= len(result)
        if repeats > dist:
            result.extend((result[-dist:] * ((repeats+dist-1)//dist))[:repeats])
        else:
            start = len(result) - dist
            result.extend(result[start:start+repeats])
    assert len(result) == size and result[:4] == b'NMG9'
    return result


def read_faces():
    data = unpack_scene_nav(nav.read_bytes())
    nv, = struct.unpack_from('<I',data,4)
    points = np.frombuffer(data, dtype='<f4', offset=8, count=nv*3).reshape(-1,3)
    ne, = struct.unpack_from('<I',data,8+12*nv)
    start = 12+12*nv
    edges = np.frombuffer(data, dtype='<i4', offset=start, count=ne*6).reshape(-1,6)
    cursor = start + ne*24
    nf, = struct.unpack_from('<I',data,cursor)
    cursor += 4
    output = {}
    for idx in range(nf):
        n, = struct.unpack_from('<I',data,cursor)
        assert 3 <= n <= 14
        vertices = struct.unpack_from('<%dI'%n,data,cursor+4)
        refs = struct.unpack_from('<%dI'%n,data,cursor+4+4*n)
        meta = struct.unpack_from('<5iB',data,cursor+4+8*n)
        assert max(vertices)<nv and max(refs)<ne
        if (meta[4] & defined) == mask:
            output[idx] = (vertices,refs,meta[2])
        cursor += 25 + 8*n
    return points, edges, output, dict(format='RNM1/NMG9', vertices=nv, edges=ne, faces=nf,
                                      selectedFaces=len(output), trailingBytes=len(data)-cursor)


def read_flora():
    data = flora.read_bytes()
    assert data[:4] == b'FLR2'
    count, = struct.unpack_from('<I',data,8)
    cursor = 12
    items = []
    for _ in range(count):
        n, = struct.unpack_from('<I',data,cursor)
        cursor += 4
        key = data[cursor:cursor+n].decode()
        cursor += n
        frame = struct.unpack_from('<I20f',data,cursor)
        cursor += 84
        items.append((key,frame[13:16]))
    assert cursor == len(data)
    return items


verts, edges, faces, counts = read_faces()
plants = read_flora()
# Build 5 m grid buckets from triangles near the outdoor camera positions.
buckets = {}
for idx,(iv,refs,region) in faces.items():
    poly = verts[list(iv)].astype(float)
    if (poly[:,0].max()<510 or poly[:,0].min()>610 or
            poly[:,1].max()<500 or poly[:,1].min()>625):
        continue
    for k in range(1,len(iv)-1):
        a,b,c = poly[[0,k,k+1]]
        dx,dy,dz = b-a
        ex,ey,ez = c-a
        det = dx*ey-dy*ex
        if abs(det)<1e-7:
            continue
        record = (*a,ey/det,-ex/det,-dy/det,dx/det,dz,ez,idx)
        xmin,ymin = np.floor(np.min([a,b,c],axis=0)[:2]/5).astype(int)
        xmax,ymax = np.floor(np.max([a,b,c],axis=0)[:2]/5).astype(int)
        for gx in range(xmin,xmax+1):
            for gy in range(ymin,ymax+1):
                buckets.setdefault((gx,gy),[]).append(record)


def height(x,y):
    for a,b,z,u,w,s,t,dz,ez,idx in buckets.get((int(x//5),int(y//5)),()):
        g = u*(x-a)+w*(y-b)
        h = s*(x-a)+t*(y-b)
        if min(g,h)>=-0.00001 and g+h<=1.00001:
            return float(z+dz*g+ez*h),idx
    return float('nan'),-1


def rounded(values):
    return [round(float(v),5) for v in values]


def describe_wall(side):
    tag = side+'_wall_lvl1'
    matches = [(i,c) for i,c in enumerate(entities) if tag in tags(c) and level_one(c)]
    assert len(matches)==1
    index, c = matches[0]
    script = c.find('scripts/script[@name="WallSegment"]')
    params = {v.get('name'):v.get('value') for v in script.findall('variables/variable')}
    assert params['SideTag']==side
    children = {key:name(ch) for ch in c.findall('children/game_entity') for key in tags(ch)}
    assert {'solid_child','broken_child'} <= children.keys()
    bounds = {}
    for key in ('_onSolidWallGenericNavmeshID','_overDebrisGenericNavmeshID',
                '_overDebrisOutsideNavmeshID'):
        region = int(params[key])
        points = {i for iv,_,g in faces.values() if g==region for i in iv}
        xyz = verts[list(points)]
        bounds[key] = dict(id=region,minimum=rounded(xyz.min(axis=0)),
                           maximum=rounded(xyz.max(axis=0)))
    return dict(entity=name(c),sourceOrderZeroBased=index,tag=tag,position=position(c),
                side=params['SideTag'],layers=layer_tags(c),children=children,regions=bounds)


left = describe_wall('left')
right = describe_wall('right')
gate = min(points_named('european_castle_gate_outer_l1'),key=lambda p:p[1])
gatehouse = points_named('sturgia_castle_gatehouse_a_l1')[0]
center = np.array([562.,565.])
longitudinal = np.array([.12,-math.sqrt(1-.12**2)])
lateral = np.array([-longitudinal[1],longitudinal[0]])


def xy(t,s):
    return center + longitudinal*t + lateral*s


def check_corridor():
    seen = set()
    elevations = []
    for t in np.linspace(-15,15,121):
        for s in np.linspace(-5,5,41):
            z,idx = height(*xy(t,s))
            assert idx >= 0 and np.isfinite(z)
            elevations.append(z)
            seen.add(idx)
    reached = {next(iter(seen))}
    while True:
        boundary = {e for i in reached for e in faces[i][1]}
        new = {i for i in seen if boundary.intersection(faces[i][1])} - reached
        if not new:
            break
        reached.update(new)
    assert seen == reached
    assert {faces[i][2] for i in seen} == {0}
    inside = []
    objects = [(name(c),position(c)) for c in entities
               if c.find('transform') is not None and level_one(c)] + plants
    for key,p in objects:
        dist = np.array(p[:2])-center
        if abs(dist@longitudinal)<=15 and abs(dist@lateral)<=5:
            inside.append(key)
    assert set(inside) <= {'envmap_probe','sp_player_outside','defender_boundry'}
    return dict(width=10,length=30,sampleSpacing=.25,samples=len(elevations),
                zRange=rounded([min(elevations),max(elevations)]),
                connectedFaceCount=len(seen),faceIndices=sorted(seen),
                region=0,positionsOfSceneOrFloraOriginsInside=inside)


actor_ends = []
def formation(sign):
    team = preset['Attackers' if sign == 1 else 'Defenders']
    x0,y0,z0 = team['Position']
    assert np.allclose([x0,y0], xy(12.5*sign,0)) and abs(height(x0,y0)[0]-z0)<.01
    angle = team['DirectionRadians']
    direction = [-math.sin(angle),math.cos(angle)]
    assert np.allclose(direction, -sign*longitudinal)
    assert team['RowWidth']==8 and team['Spacing']==1.2
    assert sum(t['Count'] for t in team['Troops']) == 16
    rows = []
    for i in range(16):
        u = (i%8-3.5)*1.2
        w = -(i//8)*1.2
        x = x0+math.cos(angle)*u-math.sin(angle)*w
        y = y0+math.sin(angle)*u+math.cos(angle)*w
        z,idx = height(x,y)
        assert idx>=0 and abs(z-z0)<2
        assert (np.array([x,y])-np.array(gate[:2]))@longitudinal>25
        rows.append([x,y,z])
        actor_ends.extend([(x,y,z),(x,y,z+1.85)])
    return dict(frontRowCenter=rounded([x0,y0,z0]),direction=rounded(direction),
                directionRadians=round(angle,9),rowWidth=8,count=16,spacing=1.2,
                maxZDelta=round(max(abs(p[2]-z0) for p in rows),4),
                minDistanceFromGateXY=round(min(math.dist(p[:2],gate[:2]) for p in rows),4),
                positions=[rounded(p) for p in rows])


formation_a = formation(1)
formation_b = formation(-1)

# Camera samples are exported by FilmPresetHarness using the production
# interpolation code and a moving synthetic target, without any raycast correction.
shots = []
for i,shot in enumerate(preset['Shots']):
    frames = trajectory[trajectory[:,1] == i]
    assert len(frames) == 30*shot['Seconds'] and np.allclose(frames[:,8],shot['Fov'])
    shots.append([(row[2:5].tolist(),row[5:8].tolist(),float(row[8])) for row in frames])


def project(eye,look_at,fov,points):
    front = look_at-eye
    front /= np.linalg.norm(front)
    right_axis = np.cross(front,[0.,0.,1.])
    right_axis /= np.linalg.norm(right_axis)
    up = np.cross(right_axis,front)
    p = np.array(points)-eye
    depth = p@front
    assert (depth>0).all()
    scale = depth*math.tan(math.radians(fov)/2)
    return np.column_stack([(p@right_axis)/(scale*16/9),(p@up)/scale])


def sample_ray(eye,point):
    differences = []
    holes = 0
    for x,y,z in np.linspace(eye,point,125):
        floor,idx = height(x,y)
        if idx<0:
            holes += 1
        else:
            differences.append(z-floor)
    return min(differences),holes


def validate_shot(i):
    first,last = shots[i][0],shots[i][-1]
    camera_clearance = []
    ray_clearance = []
    screen_actors = []
    screen_landmarks = []
    screen_extents = []
    gaps = {}
    landmarks = {
        'leftWall':np.array(left['position'])+[0,0,8.7],
        'outerGate':np.array(gate)+[0,0,3],
        'rightGap':np.array([578.91,612.44,84.5])
    }
    # The right opening sightline aims just above the outside debris navmesh.
    debris = right['regions']['_overDebrisOutsideNavmeshID']
    assert all(debris['minimum'][n]<=landmarks['rightGap'][n]<=debris['maximum'][n]
               for n in (0,1))
    approx_extents = [(x+dx,y,z+dz) for x,y,z in (left['position'],gate,right['position'])
                      for dx in (-5,5) for dz in (0,10)]
    for pos,target,fov in shots[i]:
        eye,look_at = np.array(pos),np.array(target)
        floor,idx = height(*eye[:2])
        assert idx>=0 and eye[2]>floor, (i,eye,floor)
        camera_clearance.append(eye[2]-floor)
        margin,holes = sample_ray(eye,look_at)
        assert margin>0 and holes==0, (i,eye,look_at,margin,holes)
        ray_clearance.append(margin)
        if i==0:
            actors = project(eye,look_at,fov,actor_ends)
            points = project(eye,look_at,fov,list(landmarks.values()))
            frame = project(eye,look_at,fov,approx_extents)
            assert max(np.abs(actors).max(),np.abs(points).max(),np.abs(frame).max()) < 1
            screen_actors.append(float(np.abs(actors).max()))
            screen_landmarks.append(.5+.5*points[:,0])
            screen_extents.append(float(np.abs(frame).max()))
            for key,target in landmarks.items():
                minimum,missing = sample_ray(eye,target)
                assert minimum>0
                gaps.setdefault(key,[]).append((minimum,missing))
    output = dict(start=first,end=last,viewSamples=len(camera_clearance),raySamplesPerView=125,
                  minCameraAboveNavigation=round(min(camera_clearance),3),
                  minLookAtRayAboveNavigation=round(min(ray_clearance),3))
    if i==0:
        output['maxAbsNdc32Actors'] = round(max(screen_actors),4)
        output['maxAbsNdcApproxWallEnvelopes'] = round(max(screen_extents),4)
        output['landmarkChecks'] = {}
        for j,key in enumerate(landmarks):
            positions = np.array(screen_landmarks)[:,j]
            output['landmarkChecks'][key] = dict(
                point=rounded(landmarks[key]),
                fractionFromLeft=rounded([positions.min(),positions.max()]),
                minRayAboveSampledNav=round(min(pair[0] for pair in gaps[key]),3),
                maxUnsampledOf125=max(pair[1] for pair in gaps[key]))
    return output


report = {
    'scope':'Local installed geometry and template checks, no live game or recording.',
    'limitations':[
        'Navmesh samples measure navigable faces. They cannot verify rendered geometry, runtime boundaries, particles, or moving actor occlusion.',
        'Wall sightlines can contain points outside navigation polygons. Unsampled counts are included. Projection describes framing, not pixel visibility.',
        'The production C# camera tracks synthetic movement at 30 fps using 16:9 output. Actor projection uses a standing height of 1.85 scene units.'
    ],
    'sha256':{str(path.relative_to(root)):hashlib.sha256(path.read_bytes()).hexdigest()
              for path in (xml,nav,flora,settlements)},
    'castle':dict(settlement='castle_S1',scene=scene,culture=settlement.get('culture'),
                  sceneLevels='level_1 siege',activeMask=mask,allLayerMasks=levels,
                  gatehouse=gatehouse,outerGate=gate,playerOutside=points_named('sp_player_outside'),
                  nearMainGate=points_named('sp_outside_near_town_main_gate')),
    'walls':dict(left=left,right=right,desiredIntact='left',desiredGap='right'),
    'navigation':counts,
    'floraRecords':len(plants),
    'corridor':check_corridor(),
    'seaRaiders':formation_a,
    'sturgians':formation_b,
    'contactCenter':rounded([*center,height(*center)[0]]),
    'cameraConvention':'Keys are [position, look-at, vertical degrees] at 16:9.',
    'cameras':[validate_shot(n) for n in range(len(shots))]
}
destination = args.report
destination.parent.mkdir(parents=True,exist_ok=True)
destination.write_text(json.dumps(report,ensure_ascii=False,indent=2,allow_nan=False)+'\n',
                       encoding='utf-8')
print('Verified',report['corridor']['samples'],'samples,',
      report['corridor']['connectedFaceCount'],'connected faces, 32 formation positions,',
      sum(item['viewSamples'] for item in report['cameras']),'camera samples.')
print(destination)
