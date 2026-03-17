# FS1 Go

## Dev Setup

recommended go version >= 1.22.0

[MySQL Setup](MYSQL.md)

## lobbyd API document

[See here](lobbyd/README.md)

## runner HOWTO

[See here](runner/README.md)

## Coding Guide

[See here](CODE.md)

## File Naming Style

### go source files

    snake_case

in other words,

    lowercase + _ + lowercase

## Coding Style

> CamelCase or camelCase is base

### interface

    i or I + CamelCase

### enum (collection of constants)

    e or E + CamelCase

### all other types

    f or F + CamelCase

### global variable

    g or G + CamelCase

**Note:**

_If you provide the package of the collection of global variables, you omit G prefix_

### global function and constant

    CamelCase

### local variable, constant and function

    camelCase

### struct access variable in member function

    this

## database naming style

### table

All table names should be plural and in the snake_case

    accounts
    heroes
    found_monsters

Don't prefix user_ or player_ with table name because it is trivial

### column

    snake_case 

Suffix rules exist

  - _id : It is used as Id in the codes
  - _no : cms type
  - _dt : datetime
  - _sec : time duration as seconds
  - _ms : time duration as milliseconds

## ETC rules

### go source file layout

    package ...

    import (
        ...
    )

    // type declarations

    type ...

    // const declarations

    const ...

    // global variable declarations

    var ...

    // main and exported(global) functions
    
    func main() {
        ...
    }

    // type member functions

    // local functions

### error

error string starts with lowercase letter

when composing error with existing one, it is wrapped with %w

    eg) fmt.Errorf("cannot make directory: %w", err)

### logging

use zapper to log as JSON

log message starts with uppercase letter

key is `CamelCase`

    eg) zapper.Info("Cleanup app", "Name", gCtx.Name, "Runtime", elasped)



