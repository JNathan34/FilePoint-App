// FilePoint Web file-type mapping snapshot.
// Source SHA256: 696af918a38da267e229cc9ffb87fa66ef58b47349cd8da565da941244f25005
  const deviconBase = "https://cdn.jsdelivr.net/gh/devicons/devicon@latest/icons/";
  const officeIconBase = "https://img.icons8.com/fluent/96/";

  function remoteFileIcon(path, fallback = "description") {
    return {
      url: path.startsWith("http") ? path : `${deviconBase}${path}`,
      fallback,
    };
  }

  function materialFileIcon(material, color = "") {
    return { material, color };
  }

  function officeDocumentIcon(url, fallback, accent) {
    return {
      url,
      fallback,
      documentBadge: true,
      accent,
    };
  }

  function fileTypeIconSpec(rawName) {
    const name = String(rawName || "");
    const lower = name.toLowerCase();
    const base = lower.split("/").pop() || lower;
    const dot = base.lastIndexOf(".");
    const ext = dot > 0 ? base.slice(dot + 1) : "";

    // Filename-specific developer files.
    if (base === "dockerfile" || /^dockerfile\./.test(base) ||
        /^docker-compose(?:\..+)?\.ya?ml$/.test(base) ||
        /^compose(?:\..+)?\.ya?ml$/.test(base)) {
      return remoteFileIcon("docker/docker-original.svg", "deployed_code");
    }
    if (base === "makefile" || base === "gnumakefile" || base === "cmakelists.txt") {
      return materialFileIcon("terminal", "#90caf9");
    }
    if (base === ".gitignore" || base === ".gitattributes" || base === ".gitmodules") {
      return remoteFileIcon("git/git-original.svg", "source");
    }
    if (base === ".env" || /^\.env\./.test(base)) {
      return materialFileIcon("tune", "#90a4ae");
    }
    if (base === "requirements.txt" || base === "pyproject.toml" ||
        base === "pipfile" || base === "pipfile.lock") {
      return remoteFileIcon("python/python-original.svg", "code");
    }
    if (base === "package.json" || base === "package-lock.json" ||
        base === "yarn.lock" || base === "pnpm-lock.yaml") {
      return remoteFileIcon("nodejs/nodejs-original.svg", "data_object");
    }
    if (base === "pom.xml") {
      return remoteFileIcon("maven/maven-original.svg", "construction");
    }
    if (base === "build.gradle" || base === "settings.gradle" ||
        base === "gradle.properties" || base.endsWith(".gradle.kts")) {
      return remoteFileIcon("gradle/gradle-original.svg", "construction");
    }
    if (base === "composer.json" || base === "composer.lock") {
      return remoteFileIcon("php/php-original.svg", "code");
    }
    if (base === "gemfile" || base === "gemfile.lock") {
      return remoteFileIcon("ruby/ruby-original.svg", "code");
    }
    if (base === "go.mod" || base === "go.sum") {
      return remoteFileIcon("go/go-original.svg", "code");
    }
    if (base === "cargo.toml" || base === "cargo.lock") {
      return remoteFileIcon("rust/rust-original.svg", "code");
    }

    // Microsoft Office.
    if (["doc", "docx", "docm", "dot", "dotx", "dotm"].includes(ext)) {
      return officeDocumentIcon(`${officeIconBase}microsoft-word-2025.png`, "description", "#185ABD");
    }
    if (["xls", "xlsx", "xlsm", "xlsb", "xlt", "xltx", "xltm"].includes(ext)) {
      return officeDocumentIcon(`${officeIconBase}microsoft-excel-2025.png`, "table", "#107C41");
    }
    if (["ppt", "pptx", "pptm", "pps", "ppsx", "pot", "potx"].includes(ext)) {
      return officeDocumentIcon("https://img.icons8.com/fluency/96/microsoft-powerpoint-2019.png", "slideshow", "#D24726");
    }
    if (ext === "one") {
      return officeDocumentIcon(`${officeIconBase}microsoft-onenote-2025.png`, "description", "#7719AA");
    }
    if (["accdb", "mdb", "accde", "accdt"].includes(ext)) {
      return officeDocumentIcon(`${officeIconBase}microsoft-access-2019.png`, "database", "#A4373A");
    }

    // Programming languages and web development.
    const remoteByExt = {
      py: "python/python-original.svg",
      pyw: "python/python-original.svg",
      pyx: "python/python-original.svg",
      java: "java/java-original.svg",
      jar: "java/java-original.svg",
      js: "javascript/javascript-original.svg",
      mjs: "javascript/javascript-original.svg",
      cjs: "javascript/javascript-original.svg",
      ts: "typescript/typescript-original.svg",
      jsx: "react/react-original.svg",
      tsx: "react/react-original.svg",
      html: "html5/html5-original.svg",
      htm: "html5/html5-original.svg",
      css: "css3/css3-original.svg",
      scss: "sass/sass-original.svg",
      sass: "sass/sass-original.svg",
      php: "php/php-original.svg",
      phtml: "php/php-original.svg",
      rb: "ruby/ruby-original.svg",
      go: "go/go-original.svg",
      rs: "rust/rust-original.svg",
      c: "c/c-original.svg",
      h: "c/c-original.svg",
      cpp: "cplusplus/cplusplus-original.svg",
      cc: "cplusplus/cplusplus-original.svg",
      cxx: "cplusplus/cplusplus-original.svg",
      hpp: "cplusplus/cplusplus-original.svg",
      cs: "csharp/csharp-original.svg",
      swift: "swift/swift-original.svg",
      kt: "kotlin/kotlin-original.svg",
      kts: "kotlin/kotlin-original.svg",
      dart: "dart/dart-original.svg",
      lua: "lua/lua-original.svg",
      sh: "bash/bash-original.svg",
      bash: "bash/bash-original.svg",
      zsh: "bash/bash-original.svg",
      ps1: "powershell/powershell-original.svg",
      psm1: "powershell/powershell-original.svg",
      vue: "vuejs/vuejs-original.svg",
      svelte: "svelte/svelte-original.svg",
      ipynb: "jupyter/jupyter-original.svg",
      r: "r/r-original.svg",
      scala: "scala/scala-original.svg",
      groovy: "groovy/groovy-original.svg",
      pl: "perl/perl-original.svg",
      pm: "perl/perl-original.svg",
    };
    if (remoteByExt[ext]) return remoteFileIcon(remoteByExt[ext], "code");

    // Structured/config/data files.
    if (ext === "json" || ext === "jsonc" || ext === "map") {
      return materialFileIcon("data_object", "#fbc02d");
    }
    if (ext === "xml" || ext === "xsd" || ext === "xsl" || ext === "xslt") {
      return materialFileIcon("code", "#ff9800");
    }
    if (ext === "yaml" || ext === "yml" || ext === "toml") {
      return materialFileIcon("settings", "#ffca28");
    }
    if (["sql", "sqlite", "sqlite3", "db"].includes(ext)) {
      return materialFileIcon("database", "#42a5f5");
    }
    if (["csv", "tsv"].includes(ext)) {
      return materialFileIcon("table", "#66bb6a");
    }
    if (["ini", "cfg", "conf", "config", "properties"].includes(ext)) {
      return materialFileIcon("tune", "#90a4ae");
    }
    if (["md", "markdown", "mdown"].includes(ext)) {
      return materialFileIcon("markdown", "#90caf9");
    }
    if (["txt", "log", "rtf"].includes(ext)) {
      return materialFileIcon("description", "#b0bec5");
    }

    // Documents and publishing.
    if (ext === "pdf") return materialFileIcon("picture_as_pdf", "#ef5350");
    if (["odt", "pages"].includes(ext)) return materialFileIcon("description", "#42a5f5");
    if (["ods", "numbers"].includes(ext)) return materialFileIcon("table", "#66bb6a");
    if (["odp", "key"].includes(ext)) return materialFileIcon("slideshow", "#ffa726");
    if (["epub", "mobi", "azw", "azw3"].includes(ext)) return materialFileIcon("menu_book", "#ab47bc");

    // Archives, installers and packages.
    if (["zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst"].includes(ext)) {
      return materialFileIcon("folder_zip", "#ffb74d");
    }
    if (["exe", "msi", "msix", "appx"].includes(ext)) {
      return materialFileIcon("window", "#42a5f5");
    }
    if (["apk", "aab"].includes(ext)) {
      return materialFileIcon("android", "#8bc34a");
    }
    if (["deb", "rpm", "pkg"].includes(ext)) {
      return materialFileIcon("inventory_2", "#ffb74d");
    }
    if (["iso", "img", "dmg"].includes(ext)) {
      return materialFileIcon("album", "#b39ddb");
    }
    if (ext === "torrent") return materialFileIcon("download", "#42a5f5");

    // Fonts, certificates and keys.
    if (["ttf", "otf", "woff", "woff2", "eot"].includes(ext)) {
      return materialFileIcon("font_download", "#26c6da");
    }
    if (["pem", "crt", "cer", "pfx", "p12", "key"].includes(ext)) {
      return materialFileIcon("key", "#ffd54f");
    }

    // Creative/3D/project files.
    if (["psd", "xcf"].includes(ext)) return materialFileIcon("image", "#42a5f5");
    if (["ai", "eps", "svg"].includes(ext)) return materialFileIcon("draw", "#ff9800");
    if (["blend", "obj", "fbx", "stl", "gltf", "glb"].includes(ext)) {
      return materialFileIcon("deployed_code", "#26c6da");
    }

    // Preserve FileBrowser's real thumbnail/preview handling for photos and media,
    // so those continue to show cover art rather than a generic icon.
    return null;
  }

module.exports = fileTypeIconSpec;
