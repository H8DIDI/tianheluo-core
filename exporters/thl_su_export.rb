# encoding: UTF-8
# 天河落 · SketchUp 导出到 Revit（导出包）  v0.1.0   MIT License
#
# 用法：把本文件放进 SketchUp 的 Plugins 文件夹（扩展程序 → 扩展程序管理器旁边的「插件文件夹」，
#       一般是 %APPDATA%\SketchUp\SketchUp 20xx\SketchUp\Plugins），重启 SketchUp。
#       选中要导出的组件/群组 → 菜单「扩展程序 → 天河落：导出到 Revit 族」→ 选文件夹。
#       然后在 Revit 里运行天河落插件「SU/犀牛转族」→「选 SU/犀牛导出包文件夹」。
# 导出内容：每个组件定义一个 OBJ（毫米、Z 朝上、组件原点 = 族插入点）+ 材质颜色 + manifest.json：
#   组件名、描述、图层/标记、动态组件属性（长度自动换算成毫米）、IFC 分类和其他属性字典 → Revit 族参数；
#   同一个组件的多个实例属性不同（比如动态组件改过尺寸）→ Revit 里的多个族类型。
# 只读模型，不修改 SketchUp 文件。SketchUp 2017 及以上。

require 'sketchup.rb'
require 'json'

module THL
  module SUExport
    VERSION = '0.1.0'.freeze
    INCH_MM = 25.4
    SKIP_DICTS = %w[dynamic_attributes GSU_ContributorsInfo SU_DefinitionSet SU_InstanceSet].freeze
    LENGTH_UNITS = %w[INCHES CENTIMETERS MILLIMETERS METERS FEET DEFAULT].freeze

    def self.safe(name)
      s = name.to_s.gsub(/[\\\/:*?"<>|\r\n\t]/, '_').strip
      s = '组件' if s.empty?
      s[0, 80]
    end

    def self.fmt(v)
      if v.is_a?(Float)
        s = format('%.4f', v).sub(/0+\z/, '').sub(/\.\z/, '')
        s
      else
        v.to_s
      end
    end

    def self.mat_color(mat)
      return [200, 200, 200, 1.0] if mat.nil?
      c = mat.color
      [c.red, c.green, c.blue, mat.alpha.to_f]
    end

    def self.mat_name(mat)
      return '默认' if mat.nil?
      n = mat.respond_to?(:display_name) ? mat.display_name : mat.name
      n.to_s.empty? ? '默认' : n.to_s
    end

    # 遍历实体，把面拆成三角形累加到 acc（顶点按 0.01 mm 合并，镜像的组件自动翻转三角形方向）
    def self.collect(ents, tr, inherited, acc)
      ents.each do |e|
        next if e.respond_to?(:hidden?) && e.hidden?
        if e.is_a?(Sketchup::Face)
          mat = e.material || inherited
          name = mat_name(mat)
          acc[:mats][name] ||= mat_color(mat)
          list = (acc[:groups][name] ||= [])
          mesh = e.mesh(0)
          ids = mesh.points.map do |pt|
            p = tr * pt
            key = [(p.x * INCH_MM).round(2), (p.y * INCH_MM).round(2), (p.z * INCH_MM).round(2)]
            acc[:index][key] ||= begin
              acc[:verts] << key
              acc[:verts].length - 1
            end
          end
          flip = acc[:flip]
          mesh.polygons.each do |poly|
            idx = poly.map { |i| ids[i.abs - 1] }
            (1...(idx.length - 1)).each do |j|
              tri = [idx[0], idx[j], idx[j + 1]]
              next if tri.uniq.length < 3
              list << (flip ? [tri[0], tri[2], tri[1]] : tri)
            end
          end
        elsif e.is_a?(Sketchup::Group) || e.is_a?(Sketchup::ComponentInstance)
          sub = e.is_a?(Sketchup::Group) ? (e.respond_to?(:definition) ? e.definition.entities : e.entities) : e.definition.entities
          t2 = tr * e.transformation
          old = acc[:flip]
          acc[:flip] = mirrored?(t2)
          collect(sub, t2, e.material || inherited, acc)
          acc[:flip] = old
        end
      end
    end

    def self.mirrored?(t)
      x = t.xaxis
      y = t.yaxis
      z = t.zaxis
      x.cross(y).dot(z) < 0
    end

    # 动态组件属性：实例上的值优先，长度换算成毫米，用 _xxx_label 作参数名
    def self.dc_params(ent, defn)
      out = {}
      [defn, ent].each do |src|
        d = src && src.attribute_dictionary('dynamic_attributes')
        next unless d
        d.each_pair do |k, v|
          next if k.to_s.start_with?('_')
          label = d["_#{k}_formlabel"] || d["_#{k}_label"] || k
          label = k if label.to_s.empty?
          units = d["_#{k}_units"].to_s.upcase
          if %w[lenx leny lenz x y z].include?(k.to_s) || (LENGTH_UNITS.include?(units) && units != 'DEFAULT' && v.is_a?(Numeric))
            begin
              v = format('%.1f', v.to_f * INCH_MM).sub(/\.0\z/, '') + ' mm'
            rescue StandardError
              v = v.to_s
            end
          end
          out[label.to_s] = fmt(v)
        end
      end
      out
    end

    def self.flatten_dict(d, prefix, out, depth = 0)
      return if d.nil? || depth > 4 || out.length > 200
      d.each_pair do |k, v|
        next if k.to_s.start_with?('_')
        key = prefix.empty? ? k.to_s : "#{prefix}.#{k}"
        out[key] = fmt(v) unless v.is_a?(Array) || v.is_a?(Hash)
      end
      (d.attribute_dictionaries || []).each do |sub|
        if sub['value']
          out["#{prefix}.#{sub.name}".sub(/\A\./, '')] = fmt(sub['value'])
        else
          flatten_dict(sub, prefix.empty? ? sub.name : "#{prefix}.#{sub.name}", out, depth + 1)
        end
      end
    end

    def self.other_params(defn)
      out = {}
      (defn.attribute_dictionaries || []).each do |d|
        next if SKIP_DICTS.include?(d.name)
        if d.name == 'AppliedSchemaTypes'
          d.each_pair { |k, v| out["分类.#{k}"] = v.to_s }
        else
          flatten_dict(d, d.name, out)
        end
      end
      out
    end

    def self.export
      model = Sketchup.active_model
      sel = model.selection.to_a.select { |e| e.is_a?(Sketchup::ComponentInstance) || e.is_a?(Sketchup::Group) }
      if sel.empty?
        UI.messagebox('先选中要导出的组件或群组（可以多选）。每种组件导出成一个 Revit 族。')
        return
      end
      folder = UI.select_directory(title: '导出包存到哪个文件夹（建议新建一个空文件夹）')
      return unless folder
      by_def = {}
      sel.each do |e|
        defn = e.is_a?(Sketchup::Group) ? (e.respond_to?(:definition) ? e.definition : nil) : e.definition
        key = defn || e
        (by_def[key] ||= []) << e
      end
      items = []
      used = {}
      by_def.each do |defn, insts|
        first = insts.first
        ents = defn.respond_to?(:entities) ? defn.entities : first.entities
        acc = { verts: [], index: {}, groups: {}, mats: {}, flip: false }
        collect(ents, Geom::Transformation.new, first.material, acc)
        next if acc[:verts].empty?
        name = first.name.to_s.empty? ? (defn.respond_to?(:name) ? defn.name : '群组') : first.name
        name = defn.name if first.is_a?(Sketchup::ComponentInstance) && !defn.name.to_s.empty?
        base = safe(name)
        base = "#{base}_#{used[base]}" if used[base]
        used[base] = (used[base] || 1) + 1
        obj = "#{base}.obj"
        mtl = "#{base}.mtl"
        File.open(File.join(folder, mtl), 'w:UTF-8') do |f|
          acc[:mats].each do |n, c|
            f.puts "newmtl #{n}"
            f.puts format('Kd %.4f %.4f %.4f', c[0] / 255.0, c[1] / 255.0, c[2] / 255.0)
            f.puts format('d %.3f', c[3])
            f.puts
          end
        end
        File.open(File.join(folder, obj), 'w:UTF-8') do |f|
          f.puts '# 天河落 SketchUp 导出（毫米，Z 朝上）'
          f.puts "mtllib #{mtl}"
          acc[:verts].each { |v| f.puts format('v %.2f %.2f %.2f', v[0], v[1], v[2]) }
          acc[:groups].each do |g, tris|
            f.puts "usemtl #{g}"
            tris.each { |t| f.puts "f #{t[0] + 1} #{t[1] + 1} #{t[2] + 1}" }
          end
        end
        params = {}
        if defn.respond_to?(:description) && !defn.description.to_s.empty?
          params['描述'] = defn.description.to_s
        end
        params['组件名'] = defn.name.to_s if defn.respond_to?(:name)
        begin
          params['标记'] = first.layer.name.to_s
        rescue StandardError
          nil
        end
        params.merge!(other_params(defn)) if defn.respond_to?(:attribute_dictionaries)
        types = []
        seen = {}
        insts.each do |inst|
          dc = dc_params(inst, defn.respond_to?(:attribute_dictionary) ? defn : nil)
          sig = dc.to_a.sort.to_s
          next if seen[sig]
          seen[sig] = true
          tname = inst.name.to_s.empty? ? "#{name} #{types.length + 1}" : inst.name.to_s
          types << { 'name' => tname, 'params' => dc }
        end
        types = [] if types.length == 1 && types[0]['params'].empty?
        if types.length == 1
          params.merge!(types[0]['params'])
          types = []
        end
        items << { 'name' => name.to_s, 'obj' => obj, 'params' => params, 'types' => types,
                   'source_file' => File.basename(model.path.to_s) }
      end
      man = { 'format' => 'thl-model-pack', 'version' => 1, 'source' => 'sketchup',
              'source_version' => Sketchup.version.to_s, 'exporter' => VERSION, 'unit' => 'mm', 'up' => 'z',
              'origin' => 'component', 'file' => File.basename(model.path.to_s), 'items' => items }
      File.open(File.join(folder, 'manifest.json'), 'w:UTF-8') { |f| f.write(JSON.pretty_generate(man)) }
      UI.messagebox("导出了 #{items.length} 个组件到：\n#{folder}\n\n在 Revit 里运行天河落插件「SU/犀牛转族」→「选 SU/犀牛导出包文件夹」，选这个文件夹。")
    rescue StandardError => e
      UI.messagebox("导出失败：#{e.message}")
    end

    unless file_loaded?(__FILE__)
      menu = UI.menu('Extensions') rescue UI.menu('Plugins')
      menu.add_item('天河落：导出到 Revit 族') { THL::SUExport.export }
      file_loaded(__FILE__)
    end
  end
end
